// FFXU (lane B595, mp-net): the two transports. The framing is checked against a small loopback peer in the test; the
// TestRelay cases run against the real relay program, started by tools/tests/net_relay_tests.sh, and skip without it.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using FFXU.Modding.Net;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>The loopback relay a script started for the tests that need one.</summary>
    internal static class ModNetTestRelay
    {
        /// <summary>A generous limit for a step that takes milliseconds: a failure, never a speed check.</summary>
        public const int LimitMs = 20000;

        public static NetAddress Address(string scheme)
        {
            string port = Environment.GetEnvironmentVariable("FFXU_TEST_RELAY_PORT");
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FFXU_TEST_RELAY_BIN")) || string.IsNullOrEmpty(port))
                Assert.Ignore("no test relay (FFXU_TEST_RELAY_BIN is unset): run tools/tests/net_relay_tests.sh");
            var a = NetAddress.Parse(scheme == "tcp" ? "tcp://127.0.0.1:" + port : scheme + "://127.0.0.1:" + port + "/ffxmp", out string why);
            Assert.That(a, Is.Not.Null, why);
            Assert.That(a.Loopback, Is.True);
            return a;
        }
    }

    /// <summary>Collects what a connection reports, for the test's thread.</summary>
    internal sealed class ModNetEvents : INetEvents
    {
        private readonly object _gate = new object();
        private readonly Queue<byte[]> _bodies = new Queue<byte[]>();
        public bool Open;
        public string LostWhy;
        public NetEnd End;
        public int Parts;

        public void Opened(INetConnection from) { lock (_gate) { Open = true; Monitor.PulseAll(_gate); } }
        public void Received(INetConnection from, byte[] body) { lock (_gate) { _bodies.Enqueue(body); Monitor.PulseAll(_gate); } }
        public void Heard(INetConnection from) { lock (_gate) Parts++; }
        public void Lost(INetConnection from, string why, NetEnd end) { lock (_gate) { LostWhy = why; End = end; Monitor.PulseAll(_gate); } }

        private bool Wait(Func<bool> done)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            lock (_gate)
            {
                while (!done())
                {
                    int left = ModNetTestRelay.LimitMs - (int)clock.ElapsedMilliseconds;
                    if (left <= 0) return false;
                    Monitor.Wait(_gate, left);
                }
                return true;
            }
        }

        public void WaitOpen() => Assert.That(Wait(() => Open || LostWhy != null) && Open, Is.True, "not open: " + LostWhy);
        public string WaitLost() { Assert.That(Wait(() => LostWhy != null), Is.True, "still open"); return LostWhy; }

        public byte[] Next()
        {
            Assert.That(Wait(() => _bodies.Count > 0 || LostWhy != null), Is.True, "nothing came");
            lock (_gate) { Assert.That(_bodies.Count, Is.GreaterThan(0), "lost: " + LostWhy); return _bodies.Dequeue(); }
        }

        public byte[] NextOf(byte type)
        {
            while (true) { var body = Next(); if (body[0] == type) return body; }
        }
    }

    public sealed class ModNetTransportTests
    {
        private TcpListener _listener;
        private INetConnection _connection;

        [TearDown]
        public void Close() { _connection?.Drop(); _connection = null; _listener?.Stop(); _listener = null; }

        private NetAddress Listen()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            return NetAddress.Parse("tcp://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port, out _);
        }

        private (ModNetEvents Events, Socket Peer) Connect()
        {
            var events = new ModNetEvents();
            _connection = new NetDialer(Listen()).Dial(ModNetTestRelay.LimitMs, events);
            var peer = _listener.AcceptSocket();
            peer.ReceiveTimeout = peer.SendTimeout = ModNetTestRelay.LimitMs;
            events.WaitOpen();
            return (events, peer);
        }

        private static byte[] ReadExactly(Socket s, int count)
        {
            var data = new byte[count];
            for (int at = 0; at < count;)
            {
                int got = s.Receive(data, at, count - at, SocketFlags.None);
                Assert.That(got, Is.GreaterThan(0), "the connection ended early");
                at += got;
            }
            return data;
        }

        [Test]
        public void TcpFramesHaveALittleEndianLength()
        {
            var (events, peer) = Connect();
            using (peer)
            {
                _connection.Write(new byte[] { 0x07, 1, 2 });
                Assert.That(ReadExactly(peer, 7), Is.EqualTo(new byte[] { 3, 0, 0, 0, 0x07, 1, 2 }));
                // two frames, cut in the middle of the second's length and body
                peer.Send(new byte[] { 2, 0, 0, 0, 0x8A, 9, 3, 0 });
                Assert.That(events.Next(), Is.EqualTo(new byte[] { 0x8A, 9 }));
                peer.Send(new byte[] { 0, 0, 0x8B, 5 });
                peer.Send(new byte[] { 6 });
                Assert.That(events.Next(), Is.EqualTo(new byte[] { 0x8B, 5, 6 }));
            }
        }

        [Test]
        public void ABodyOfTheLargestSizeGoesBothWays()
        {
            var (events, peer) = Connect();
            using (peer)
            {
                var body = new byte[NetConnection.MaxBody];
                for (int i = 0; i < body.Length; i++) body[i] = (byte)(i * 31 >> 3);
                _connection.Write(body);
                Assert.That(ReadExactly(peer, 4), Is.EqualTo(new byte[] { 0, 0, 16, 0 }));
                byte[] back = ReadExactly(peer, body.Length);
                Assert.That(back, Is.EqualTo(body));
                peer.Send(new byte[] { 0, 0, 16, 0 });
                peer.Send(back);
                Assert.That(events.Next(), Is.EqualTo(body));
                Assert.That(events.Parts, Is.GreaterThan(0), "a long body says it is still arriving");
            }
        }

        [TestCase(new byte[] { 0, 0, 0, 0 })]
        [TestCase(new byte[] { 1, 0, 16, 0 })]
        [TestCase(new byte[] { 255, 255, 255, 255 })]
        public void ALengthOutsideTheLimitsEndsTheConnection(byte[] length)
        {
            var (events, peer) = Connect();
            using (peer)
            {
                peer.Send(length);
                Assert.That(events.WaitLost(), Is.EqualTo("the relay sent a frame of a wrong size"));
            }
        }

        [Test]
        public void FinishWritesWhatIsQueuedThenCloses()
        {
            var (events, peer) = Connect();
            using (peer)
            {
                for (byte i = 0; i < 50; i++) _connection.Write(new byte[] { 0x02, i });
                _connection.Write(new byte[] { NetType.Bye });
                _connection.Finish();
                _connection.Write(new byte[] { 0x02, 99 });
                for (byte i = 0; i < 50; i++) Assert.That(ReadExactly(peer, 6), Is.EqualTo(new byte[] { 2, 0, 0, 0, 2, i }));
                Assert.That(ReadExactly(peer, 5), Is.EqualTo(new byte[] { 1, 0, 0, 0, NetType.Bye }));
                Assert.That(peer.Receive(new byte[1]), Is.EqualTo(0), "then the end, and nothing written after Finish");
                peer.Close();
                Assert.That(_connection.WaitClosed(ModNetTestRelay.LimitMs), Is.True);
            }
        }

        [Test]
        public void AClosedPeerIsReportedOnce()
        {
            var (events, peer) = Connect();
            peer.Shutdown(SocketShutdown.Both);
            peer.Close();
            Assert.That(events.WaitLost(), Is.EqualTo("the relay closed the connection"));
            Assert.That(events.End, Is.EqualTo(NetEnd.Closed));
        }

        [Test]
        public void ARefusedConnectionSaysSoWithoutTheAddress()
        {
            var address = Listen();
            _listener.Stop();
            foreach (string text in new[] { "tcp://127.0.0.1:" + address.Port, "ws://127.0.0.1:" + address.Port + "/ffxmp" })
            {
                var events = new ModNetEvents();
                _connection = new NetDialer(NetAddress.Parse(text, out _)).Dial(ModNetTestRelay.LimitMs, events);
                string why = events.WaitLost();
                Assert.That(why, Is.Not.Empty);
                Assert.That(why, Does.Not.Contain("127.0.0.1").And.Not.Contain(address.Port.ToString()));
            }
        }

        // ---- a peer that takes the connection and then says nothing (a hung proxy) ------------------------------------

        private (ModNetEvents Events, Socket Peer) ConnectSilent(string scheme, int timeoutMs)
        {
            string text = "://127.0.0.1:" + Listen().Port + (scheme == "tcp" ? "" : "/ffxmp");
            var events = new ModNetEvents();
            _connection = new NetDialer(NetAddress.Parse(scheme + text, out _)).Dial(timeoutMs, events);
            var peer = _listener.AcceptSocket();
            peer.ReceiveTimeout = peer.SendTimeout = ModNetTestRelay.LimitMs;
            return (events, peer);
        }

        /// <summary>Reads what the client sent until the client's end of the connection is gone.</summary>
        private static void AssertPeerSeesTheEnd(Socket peer)
        {
            var data = new byte[4096];
            try { while (peer.Receive(data) > 0) { } }
            catch (SocketException e) { Assert.That(e.SocketErrorCode, Is.EqualTo(SocketError.ConnectionReset), "the socket is still open"); }
        }

        [TestCase("ws")]
        [TestCase("wss")]
        public void ASilentPeerIsGivenUpWithinTheLimit(string scheme)
        {
            var (events, peer) = ConnectSilent(scheme, 300);
            using (peer)
            {
                Assert.That(events.WaitLost(), Is.EqualTo("the relay did not answer"));
                Assert.That(events.Open, Is.False);
                Assert.That(_connection.WaitClosed(ModNetTestRelay.LimitMs), Is.True, "its thread ends");
                AssertPeerSeesTheEnd(peer);
            }
        }

        [TestCase("tcp")]
        [TestCase("ws")]
        [TestCase("wss")]
        public void DropEndsAConnectionToASilentPeer(string scheme)
        {
            var (events, peer) = ConnectSilent(scheme, 10 * ModNetTestRelay.LimitMs);
            using (peer)
            {
                if (scheme != "tcp") Assert.That(peer.Receive(new byte[1]), Is.EqualTo(1), "it is inside the handshake");
                _connection.Drop();
                Assert.That(_connection.WaitClosed(ModNetTestRelay.LimitMs), Is.True, "its thread ends");
                AssertPeerSeesTheEnd(peer);
            }
        }

        // ---- the WebSocket client against a peer in the test ----------------------------------------------------------

        private static string ReadHead(Socket peer)
        {
            var b = new System.Text.StringBuilder();
            while (!b.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) b.Append((char)ReadExactly(peer, 1)[0]);
            return b.ToString();
        }

        private static string Upgrade(string head, string protocol = "ffxmp.v2", string more = "")
        {
            string key = null;
            foreach (string line in head.Split('\n'))
                if (line.StartsWith("Sec-WebSocket-Key: ", StringComparison.OrdinalIgnoreCase)) key = line.Substring(19).Trim();
            Assert.That(Convert.FromBase64String(key).Length, Is.EqualTo(16));
            string accept;
            using (var sha = System.Security.Cryptography.SHA1.Create())
                accept = Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            return "HTTP/1.1 101 Switching Protocols\r\nupgrade: WebSocket\r\nConnection: keep-alive, Upgrade\r\nSec-WebSocket-Accept: " + accept
                + "\r\nSec-WebSocket-Protocol: " + protocol + "\r\n" + more + "\r\n";
        }

        private static byte[] Ascii(string text) => System.Text.Encoding.ASCII.GetBytes(text);

        private (ModNetEvents Events, Socket Peer) ConnectWs(params byte[] withTheAnswer)
        {
            var (events, peer) = ConnectSilent("ws", ModNetTestRelay.LimitMs);
            string head = ReadHead(peer);
            Assert.That(head, Does.StartWith("GET /ffxmp HTTP/1.1\r\n").And.Contain("Sec-WebSocket-Protocol: ffxmp.v2\r\n")
                .And.Contain("Host: 127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "\r\n"));
            var answer = new List<byte>(Ascii(Upgrade(head)));
            answer.AddRange(withTheAnswer);
            peer.Send(answer.ToArray());
            events.WaitOpen();
            return (events, peer);
        }

        /// <summary>One client frame: its first byte and its payload, unmasked.</summary>
        private static (byte First, byte[] Payload) ReadClientFrame(Socket peer)
        {
            byte[] two = ReadExactly(peer, 2);
            Assert.That(two[1] & 0x80, Is.EqualTo(0x80), "a client masks every frame");
            int n = two[1] & 0x7F;
            if (n == 126) { byte[] l = ReadExactly(peer, 2); n = l[0] << 8 | l[1]; }
            else if (n == 127) { byte[] l = ReadExactly(peer, 8); n = l[4] << 24 | l[5] << 16 | l[6] << 8 | l[7]; }
            byte[] mask = ReadExactly(peer, 4), data = n == 0 ? new byte[0] : ReadExactly(peer, n);
            for (int i = 0; i < n; i++) data[i] ^= mask[i & 3];
            return (two[0], data);
        }

        [Test]
        public void WebSocketFramesAreReadWholeInPiecesAndWithTheAnswer()
        {
            // the first message comes in one packet with the upgrade's answer
            var (events, peer) = ConnectWs(0x82, 2, 0x8A, 9);
            using (peer)
            {
                Assert.That(events.Next(), Is.EqualTo(new byte[] { 0x8A, 9 }));
                // a message in three parts, with a Ping between them, cut inside a header
                peer.Send(new byte[] { 0x02, 1, 0x8B, 0x89, 2, 7 });
                peer.Send(new byte[] { 8, 0x00, 0, 0x80 });
                peer.Send(new byte[] { 2, 5, 6 });
                Assert.That(events.Next(), Is.EqualTo(new byte[] { 0x8B, 5, 6 }));
                var pong = ReadClientFrame(peer);
                Assert.That(pong.First, Is.EqualTo(0x8A));
                Assert.That(pong.Payload, Is.EqualTo(new byte[] { 7, 8 }));
                foreach (int size in new[] { 125, 126, 65535, 65536, NetConnection.MaxBody })
                {
                    var body = new byte[size];
                    for (int i = 0; i < size; i++) body[i] = (byte)(i * 31 >> 3);
                    _connection.Write(body);
                    var frame = ReadClientFrame(peer);
                    Assert.That(frame.First, Is.EqualTo(0x82));
                    Assert.That(frame.Payload, Is.EqualTo(body));
                    peer.Send(size < 126 ? new byte[] { 0x82, (byte)size } : size < 65536 ? new byte[] { 0x82, 126, (byte)(size >> 8), (byte)size }
                        : new byte[] { 0x82, 127, 0, 0, 0, 0, 0, (byte)(size >> 16), (byte)(size >> 8), (byte)size });
                    peer.Send(body);
                    Assert.That(events.Next(), Is.EqualTo(body));
                }
                Assert.That(events.Parts, Is.GreaterThan(0), "a long body says it is still arriving");
                _connection.Write(new byte[] { NetType.Bye });
                _connection.Finish();
                Assert.That(ReadClientFrame(peer).Payload, Is.EqualTo(new[] { NetType.Bye }));
                var close = ReadClientFrame(peer);
                Assert.That(close.First, Is.EqualTo(0x88));
                Assert.That(close.Payload, Is.EqualTo(new byte[] { 3, 232 }), "a normal closure, 1000");
            }
        }

        [TestCase(new byte[] { 0x82, 0 }, "the relay sent a frame of a wrong size", NetEnd.Broke)]
        [TestCase(new byte[] { 0x82, 127, 0, 0, 0, 0, 0, 16, 0, 1 }, "the relay sent a frame of a wrong size", NetEnd.Broke)]
        [TestCase(new byte[] { 0x82, 127, 255, 255, 255, 255, 255, 255, 255, 255 }, "the relay sent a frame of a wrong size", NetEnd.Broke)]
        [TestCase(new byte[] { 0x81, 1, 65 }, "the relay sent a text message", NetEnd.Broke)]
        [TestCase(new byte[] { 0x80, 1, 65 }, "the relay broke the WebSocket framing", NetEnd.Broke)]
        [TestCase(new byte[] { 0x02, 1, 65, 0x82, 1, 65 }, "the relay broke the WebSocket framing", NetEnd.Broke)]
        [TestCase(new byte[] { 0x82, 0x81, 0, 0, 0, 0, 65 }, "the relay broke the WebSocket framing", NetEnd.Broke)]
        [TestCase(new byte[] { 0xC2, 1, 65 }, "the relay broke the WebSocket framing", NetEnd.Broke)]
        [TestCase(new byte[] { 0x09, 1, 65 }, "the relay broke the WebSocket framing", NetEnd.Broke)]
        [TestCase(new byte[] { 0x88, 0 }, "the relay closed the connection", NetEnd.Closed)]
        [TestCase(new byte[] { 0x88, 2, 3, 232 }, "the relay closed the connection", NetEnd.Closed)]
        [TestCase(new byte[] { 0x88, 2, 3, 233 }, "the relay closed the connection (1001)", NetEnd.Closed)]
        [TestCase(new byte[] { 0x88, 9, 3, 240, 114, 101, 109, 111, 118, 101, 100 }, "the relay closed the connection (1008)", NetEnd.Refused)]
        public void AWebSocketEndsWithItsReason(byte[] frames, string why, NetEnd end)
        {
            var (events, peer) = ConnectWs();
            using (peer)
            {
                peer.Send(frames);
                Assert.That(events.WaitLost(), Is.EqualTo(why));
                Assert.That(events.End, Is.EqualTo(end));
            }
        }

        [TestCase("HTTP/1.1 403 Forbidden\r\n\r\n", "the relay refused the WebSocket (HTTP 403)")]
        [TestCase("nonsense\r\n\r\n", "the relay did not answer as a WebSocket")]
        [TestCase("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: AAAA\r\n\r\n",
            "the relay did not answer as a WebSocket")]
        [TestCase("protocol", "the relay does not speak ffxmp.v2")]
        [TestCase("extension", "the relay did not answer as a WebSocket")]
        [TestCase("endless", "the relay did not answer as a WebSocket")]
        public void AnAnswerThatIsNotTheUpgradeIsRefused(string answer, string why)
        {
            var (events, peer) = ConnectSilent("ws", ModNetTestRelay.LimitMs);
            using (peer)
            {
                string head = ReadHead(peer);
                if (answer == "protocol") answer = Upgrade(head, "other");
                if (answer == "extension") answer = Upgrade(head, more: "Sec-WebSocket-Extensions: permessage-deflate\r\n");
                if (answer == "endless") answer = "HTTP/1.1 101 x\r\nA: " + new string('a', 20000);
                peer.Send(Ascii(answer));
                Assert.That(events.WaitLost(), Is.EqualTo(why));
                Assert.That(events.Open, Is.False);
            }
        }

        [TestCase("tcp")]
        [TestCase("ws")]
        public void TestRelayAnswersHelloPingAndARoom(string scheme)
        {
            var events = new ModNetEvents();
            _connection = new NetDialer(ModNetTestRelay.Address(scheme)).Dial(ModNetTestRelay.LimitMs, events);
            events.WaitOpen();
            _connection.Write(NetBodies.Hello(new NetHello { Name = "Yúna", Features = NetHello.Boot | NetHello.Handover }));
            var welcome = NetBodies.ReadWelcome(events.Next());
            Assert.That(welcome.Features, Is.EqualTo(NetHello.Boot | NetHello.Handover));
            Assert.That(welcome.Boot, Is.Not.Zero);
            Assert.That(welcome.Handle, Does.StartWith("Yúna"));
            _connection.Write(NetBodies.Ping(12345));
            Assert.That(NetBodies.ReadPong(events.NextOf(NetType.Pong)).ClientMs, Is.EqualTo(12345));
            // a room, and a relay of 200 000 bytes back to ourselves: many reads and WebSocket frames
            _connection.Write(new NetWriter(0x03).Str("test").Str("").U8(4).U8(2).U32(0).Body());
            events.NextOf(0x83);
            var payload = new byte[200000];
            for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(i * 7);
            _connection.Write(new NetWriter(0x06).U8(1).U32(uint.MaxValue).U8(0).U32((uint)payload.Length).Raw(payload).Body());
            byte[] relayed = events.NextOf(0x89);
            Assert.That(relayed.Length, Is.EqualTo(1 + 4 + 1 + 1 + 8 + 8 + 4 + payload.Length));
            var tail = new byte[payload.Length];
            Buffer.BlockCopy(relayed, relayed.Length - payload.Length, tail, 0, payload.Length);
            Assert.That(tail, Is.EqualTo(payload));
            _connection.Write(NetBodies.Bye());
            _connection.Finish();
            Assert.That(_connection.WaitClosed(ModNetTestRelay.LimitMs), Is.True);
        }

        [Test]
        public void TestRelayWithAnUntrustedCertificateIsRefused()
        {
            string port = Environment.GetEnvironmentVariable("FFXU_TEST_TLS_PORT");
            if (string.IsNullOrEmpty(port)) Assert.Ignore("no test TLS peer (FFXU_TEST_TLS_PORT is unset): run tools/tests/net_relay_tests.sh");
            var events = new ModNetEvents();
            _connection = new NetDialer(NetAddress.Parse("wss://127.0.0.1:" + port + "/ffxmp", out _)).Dial(ModNetTestRelay.LimitMs, events);
            string why = events.WaitLost();
            Assert.That(events.Open, Is.False, "a self-signed certificate must never open a link");
            Assert.That(why, Is.Not.Empty);
            TestContext.WriteLine("refused: " + why);
        }
    }
}
