// FFXU (lane B595, mp-net): one connection to the relay on its own threads: a reader (which also dials) and a writer.
// It knows frame bodies and nothing of what is in them. Raw TCP carries each body behind a u32 length; a WebSocket
// carries one body per binary message. For wss:// the certificate is always checked: there is no way to turn it off.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace FFXU.Modding.Net
{
    /// <summary>How a connection ended: it broke (or never opened), the relay closed it in order, or the relay closed it
    /// because of a rule (WebSocket Close 1008).</summary>
    public enum NetEnd { Broke, Closed, Refused }

    /// <summary>What a connection reports, from its own threads. <c>Lost</c> comes at most once and last.</summary>
    internal interface INetEvents
    {
        void Opened(INetConnection from);
        void Received(INetConnection from, byte[] body);
        /// <summary>Part of a long body arrived: the relay is alive.</summary>
        void Heard(INetConnection from);
        void Lost(INetConnection from, string why, NetEnd end = NetEnd.Broke);
    }

    /// <summary>An open (or opening) connection. No call waits for the network.</summary>
    internal interface INetConnection
    {
        /// <summary>Queues one frame body. The array is not changed after this.</summary>
        void Write(byte[] body);
        /// <summary>Writes what is queued, says a normal goodbye and closes; bounded in time.</summary>
        void Finish();
        /// <summary>Cuts it at once, with no goodbye.</summary>
        void Drop();
        /// <summary>Waits until it is closed, at most <paramref name="ms"/>.</summary>
        bool WaitClosed(int ms);
    }

    internal interface INetDialer
    {
        /// <summary>Starts to open a connection; the outcome is an <c>Opened</c> or a <c>Lost</c>.</summary>
        INetConnection Dial(int timeoutMs, INetEvents events);
    }

    /// <summary>Dials one relay address, over TCP or as a WebSocket client.</summary>
    internal sealed class NetDialer : INetDialer
    {
        private readonly NetAddress _address;
        public NetDialer(NetAddress address)
        {
#if UNITY_EDITOR
            // A public relay is built in: a test that forgot to name its own must fail here, never reach it.
            if (FFXU.Runtime.UserSettings.RealDataGuard && !address.Loopback)
                throw new InvalidOperationException("ffx: a test tried to connect to a relay that is not on this machine");
#endif
            _address = address;
        }

        public INetConnection Dial(int timeoutMs, INetEvents events)
        {
            var c = _address.Scheme == NetScheme.Tcp
                ? (NetConnection)new NetTcpConnection(_address, timeoutMs, events)
                : new NetWebSocketConnection(_address, timeoutMs, events);
            c.Start();
            return c;
        }
    }

    /// <summary>A failure whose text may be shown: it names no address.</summary>
    internal sealed class NetConnectionException : Exception
    {
        public readonly NetEnd End;
        public NetConnectionException(string message, NetEnd end = NetEnd.Broke) : base(message) { End = end; }
    }

    internal abstract class NetConnection : INetConnection
    {
        public const int MaxBody = 1 << 20;
        protected const int WriteTimeoutMs = 10000;
        private const int FinishMs = 1000, GoodbyeMs = 250;

        protected readonly NetAddress Address;
        protected readonly int TimeoutMs;
        private readonly INetEvents _events;
        private readonly Queue<byte[]> _out = new Queue<byte[]>();
        private readonly ManualResetEvent _readerDone = new ManualResetEvent(false);
        private bool _open, _finish, _dropped, _lost; // guarded by _out
        private byte[] _answer; // guarded by _out: the payload WriteAnswer sends next
        private Timer _deadline; // held: a timer nobody refers to may be collected before it fires

        protected NetConnection(NetAddress address, int timeoutMs, INetEvents events)
        {
            Address = address;
            TimeoutMs = timeoutMs;
            _events = events;
        }

        public void Start() => new Thread(Read) { IsBackground = true, Name = "FFXU net read" }.Start();

        /// <summary>Opens the connection; throws when it cannot. After <see cref="TimeoutMs"/> it is cut, which must end any
        /// wait in here.</summary>
        protected abstract void Open();
        /// <summary>The next whole body; null at an orderly end.</summary>
        protected abstract byte[] ReadBody();
        protected abstract void WriteBody(byte[] body);
        /// <summary>Writes what <see cref="Answer"/> was given; on the writer's thread, as every write.</summary>
        protected virtual void WriteAnswer(byte[] payload) { }
        /// <summary>Tells the relay that nothing more comes (a normal closure).</summary>
        protected abstract void Goodbye();
        /// <summary>Ends every wait on the socket. May run on any thread and more than once.</summary>
        protected abstract void Cut();

        protected bool Dropped { get { lock (_out) return _dropped; } }
        protected void HeardPart() => _events.Heard(this);
        /// <summary>Has the writer send an answer before the next body. Only the newest waits.</summary>
        protected void Answer(byte[] payload) { lock (_out) { _answer = payload; Monitor.PulseAll(_out); } }

        public bool WaitClosed(int ms) => _readerDone.WaitOne(ms);

        private void Read()
        {
            try
            {
                using (new Timer(_ => Fail("the relay did not answer", NetEnd.Broke, true), null, TimeoutMs, Timeout.Infinite))
                {
                    Open();
                    lock (_out)
                    {
                        if (_dropped || _lost) return;
                        _open = true;
                    }
                }
                new Thread(WriteLoop) { IsBackground = true, Name = "FFXU net write" }.Start();
                _events.Opened(this);
                while (true)
                {
                    byte[] body = ReadBody();
                    if (body == null) { Fail("the relay closed the connection", NetEnd.Closed); return; }
                    _events.Received(this, body);
                }
            }
            catch (Exception e) { Fail(e); }
            finally
            {
                try { Cut(); } catch (Exception) { /* it is gone */ }
                _readerDone.Set();
            }
        }

        private void WriteLoop()
        {
            var stall = new Timer(_ => Fail("the relay stopped reading"), null, Timeout.Infinite, Timeout.Infinite);
            try
            {
                while (true)
                {
                    byte[] body, answer;
                    lock (_out)
                    {
                        while (_out.Count == 0 && _answer == null && !_finish && !_dropped) Monitor.Wait(_out);
                        if (_dropped) return;
                        answer = _answer;
                        _answer = null;
                        body = answer == null && _out.Count > 0 ? _out.Dequeue() : null;
                    }
                    if (body == null && answer == null) break;
                    stall.Change(WriteTimeoutMs, Timeout.Infinite);
                    if (answer != null) WriteAnswer(answer);
                    else WriteBody(body);
                    stall.Change(Timeout.Infinite, Timeout.Infinite);
                }
                Goodbye();
                _readerDone.WaitOne(GoodbyeMs); // the relay reads to the end before the socket goes
                Drop();
            }
            catch (Exception e) { Fail(e); }
            finally { stall.Dispose(); }
        }

        private void Fail(Exception e) => Fail(Reason(e), (e as NetConnectionException)?.End ?? NetEnd.Broke);

        private void Fail(string why, NetEnd end = NetEnd.Broke, bool onlyOpening = false)
        {
            lock (_out)
            {
                if (_lost || onlyOpening && _open) return;
                _lost = true; // before the cut: the threads it wakes have a worse reason to give
            }
            Drop();
            _events.Lost(this, why, end);
        }

        public void Write(byte[] body)
        {
            lock (_out)
            {
                if (_dropped || _finish) return;
                _out.Enqueue(body);
                Monitor.PulseAll(_out);
            }
        }

        public void Finish()
        {
            lock (_out)
            {
                if (_dropped || _finish) return;
                _finish = true;
                Monitor.PulseAll(_out);
                if (_open)
                {
                    // a relay that stopped reading must not keep the writer for ever
                    _deadline = new Timer(state => ((NetConnection)state).Drop(), this, FinishMs, Timeout.Infinite);
                    return;
                }
            }
            Drop();
        }

        public void Drop()
        {
            lock (_out)
            {
                if (_dropped) return;
                _dropped = true;
                _out.Clear();
                Monitor.PulseAll(_out);
            }
            _deadline?.Dispose();
            try { Cut(); } catch (Exception) { /* it is going away */ }
        }

        /// <summary>Why it failed, in words that name no address (a mod and the log see them).</summary>
        internal static string Reason(Exception e)
        {
            for (var x = e; x != null; x = x.InnerException)
            {
                if (x is AggregateException many && many.InnerExceptions.Count > 0) x = many.InnerExceptions[0];
                if (x is NetConnectionException own) return own.Message;
                if (x is SocketException s)
                    return s.SocketErrorCode switch
                    {
                        SocketError.ConnectionRefused => "the relay refused the connection",
                        SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain => "the relay's name was not found",
                        SocketError.TimedOut => "the relay did not answer",
                        SocketError.NetworkUnreachable or SocketError.HostUnreachable or SocketError.NetworkDown => "the relay cannot be reached",
                        SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown => "the connection broke",
                        _ => "the connection failed (" + s.SocketErrorCode + ")",
                    };
                if (x is System.Security.Authentication.AuthenticationException) return "the relay's certificate was refused";
            }
            return e is ObjectDisposedException ? "the connection broke" : "the connection failed (" + e.GetType().Name + ")";
        }
    }

    /// <summary>A connection that owns its socket, so that <see cref="Cut"/> ends every wait on it, whatever is on top.</summary>
    internal abstract class NetSocketConnection : NetConnection
    {
        private volatile Socket _socket;

        protected NetSocketConnection(NetAddress address, int timeoutMs, INetEvents events) : base(address, timeoutMs, events) { }

        protected Socket Socket => _socket;

        protected void Connect()
        {
            IPAddress[] all = Address.Fixed != null ? new[] { Address.Fixed } : Dns.GetHostAddresses(Address.Host);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Exception last = new NetConnectionException("the relay's name was not found");
            foreach (var ip in all)
            {
                int left = TimeoutMs - (int)clock.ElapsedMilliseconds;
                if (left <= 0) break;
                var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, SendTimeout = WriteTimeoutMs };
                _socket = socket;
                if (Dropped) { socket.Close(); throw new NetConnectionException("the connection was given up"); }
                try
                {
                    var wait = socket.BeginConnect(new IPEndPoint(ip, Address.Port), null, null);
                    if (!wait.AsyncWaitHandle.WaitOne(left)) throw new NetConnectionException("the relay did not answer");
                    socket.EndConnect(wait);
                    return;
                }
                catch (Exception e) { last = e; socket.Close(); }
            }
            throw last;
        }

        protected override void Cut()
        {
            var socket = _socket;
            if (socket == null) return;
            try { socket.Shutdown(SocketShutdown.Both); } catch (Exception) { /* not connected */ }
            socket.Close(); // ends a Receive that waits on another thread
        }
    }

    /// <summary>The TCP form: <c>u32 length</c> (little-endian) and the body.</summary>
    internal sealed class NetTcpConnection : NetSocketConnection
    {
        private readonly byte[] _length = new byte[4];

        public NetTcpConnection(NetAddress address, int timeoutMs, INetEvents events) : base(address, timeoutMs, events) { }

        protected override void Open() => Connect();

        protected override byte[] ReadBody()
        {
            if (!Fill(_length, false)) return null;
            uint n = (uint)(_length[0] | _length[1] << 8 | _length[2] << 16) | (uint)_length[3] << 24;
            if (n == 0 || n > MaxBody) throw new NetConnectionException("the relay sent a frame of a wrong size");
            var body = new byte[n];
            if (!Fill(body, true)) throw new NetConnectionException("the connection broke");
            return body;
        }

        /// <summary>False at an end of the stream (before the first byte, unless <paramref name="inside"/> a frame).</summary>
        private bool Fill(byte[] into, bool inside)
        {
            int part = 0;
            for (int at = 0; at < into.Length;)
            {
                int got = Socket.Receive(into, at, into.Length - at, SocketFlags.None);
                if (got <= 0)
                {
                    if (at > 0 || inside) throw new NetConnectionException("the connection broke");
                    return false;
                }
                at += got;
                if ((part += got) >= 1024 && at < into.Length) { part = 0; HeardPart(); }
            }
            return true;
        }

        protected override void WriteBody(byte[] body)
        {
            var frame = new byte[4 + body.Length];
            frame[0] = (byte)body.Length;
            frame[1] = (byte)(body.Length >> 8);
            frame[2] = (byte)(body.Length >> 16);
            frame[3] = (byte)(body.Length >> 24);
            Buffer.BlockCopy(body, 0, frame, 4, body.Length);
            for (int at = 0; at < frame.Length;)
            {
                int sent = Socket.Send(frame, at, frame.Length - at, SocketFlags.None);
                if (sent <= 0) throw new NetConnectionException("the connection broke");
                at += sent;
            }
        }

        protected override void Goodbye() => Socket.Shutdown(SocketShutdown.Send);
    }
}
