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
        public int Parts;

        public void Opened(INetConnection from) { lock (_gate) { Open = true; Monitor.PulseAll(_gate); } }
        public void Received(INetConnection from, byte[] body) { lock (_gate) { _bodies.Enqueue(body); Monitor.PulseAll(_gate); } }
        public void Heard(INetConnection from) { lock (_gate) Parts++; }
        public void Lost(INetConnection from, string why) { lock (_gate) { LostWhy = why; Monitor.PulseAll(_gate); } }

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
            Assert.That(events.WaitLost(), Is.Not.Empty);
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
