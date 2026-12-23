// FFXU (lane B595, mp-net): one connection to the relay on its own threads: a reader (which also dials) and a writer.
// It knows frame bodies and nothing of what is in them. Raw TCP carries each body behind a u32 length; a WebSocket
// carries one body per binary message. For wss:// the certificate is always checked: there is no way to turn it off.
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;

namespace FFXU.Modding.Net
{
    /// <summary>What a connection reports, from its own threads. <c>Lost</c> comes at most once and last.</summary>
    internal interface INetEvents
    {
        void Opened(INetConnection from);
        void Received(INetConnection from, byte[] body);
        /// <summary>Part of a long body arrived: the relay is alive.</summary>
        void Heard(INetConnection from);
        void Lost(INetConnection from, string why);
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
        public NetDialer(NetAddress address) => _address = address;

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
        public NetConnectionException(string message) : base(message) { }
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
        private bool _open, _finish, _dropped; // guarded by _out
        private int _lost;
        private Timer _deadline; // held: a timer nobody refers to may be collected before it fires

        protected NetConnection(NetAddress address, int timeoutMs, INetEvents events)
        {
            Address = address;
            TimeoutMs = timeoutMs;
            _events = events;
        }

        public void Start() => new Thread(Read) { IsBackground = true, Name = "FFXU net read" }.Start();

        /// <summary>Opens the connection within <see cref="TimeoutMs"/>; throws when it cannot.</summary>
        protected abstract void Open();
        /// <summary>The next whole body; null at an orderly end.</summary>
        protected abstract byte[] ReadBody();
        protected abstract void WriteBody(byte[] body);
        /// <summary>Tells the relay that nothing more comes (a normal closure).</summary>
        protected abstract void Goodbye();
        /// <summary>Ends every wait on the socket. May run on any thread and more than once.</summary>
        protected abstract void Cut();

        protected bool Dropped { get { lock (_out) return _dropped; } }
        protected void HeardPart() => _events.Heard(this);

        public bool WaitClosed(int ms) => _readerDone.WaitOne(ms);

        private void Read()
        {
            try
            {
                Open();
                lock (_out)
                {
                    if (_dropped) { Cut(); return; }
                    _open = true;
                }
                new Thread(WriteLoop) { IsBackground = true, Name = "FFXU net write" }.Start();
                _events.Opened(this);
                while (true)
                {
                    byte[] body = ReadBody();
                    if (body == null) { Fail("the relay closed the connection"); return; }
                    _events.Received(this, body);
                }
            }
            catch (Exception e) { Fail(Reason(e)); }
            finally { _readerDone.Set(); }
        }

        private void WriteLoop()
        {
            try
            {
                while (true)
                {
                    byte[] body;
                    lock (_out)
                    {
                        while (_out.Count == 0 && !_finish && !_dropped) Monitor.Wait(_out);
                        if (_dropped) return;
                        body = _out.Count > 0 ? _out.Dequeue() : null;
                    }
                    if (body == null) break;
                    WriteBody(body);
                }
                Goodbye();
                _readerDone.WaitOne(GoodbyeMs); // the relay reads to the end before the socket goes
                Drop();
            }
            catch (Exception e) { Fail(Reason(e)); }
        }

        private void Fail(string why)
        {
            Drop();
            if (Interlocked.Exchange(ref _lost, 1) == 0) _events.Lost(this, why);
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
            string cancelled = null;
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
                if (x is OperationCanceledException) cancelled = "the relay did not answer";
            }
            if (cancelled != null) return cancelled;
            return e is WebSocketException ? "the WebSocket connection failed" : e is ObjectDisposedException ? "the connection broke"
                : "the connection failed (" + e.GetType().Name + ")";
        }
    }

    /// <summary>The TCP form: <c>u32 length</c> (little-endian) and the body.</summary>
    internal sealed class NetTcpConnection : NetConnection
    {
        private volatile Socket _socket;
        private readonly byte[] _length = new byte[4];

        public NetTcpConnection(NetAddress address, int timeoutMs, INetEvents events) : base(address, timeoutMs, events) { }

        protected override void Open()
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
                int got = _socket.Receive(into, at, into.Length - at, SocketFlags.None);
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
                int sent = _socket.Send(frame, at, frame.Length - at, SocketFlags.None);
                if (sent <= 0) throw new NetConnectionException("the connection broke");
                at += sent;
            }
        }

        protected override void Goodbye() => _socket.Shutdown(SocketShutdown.Send);

        protected override void Cut()
        {
            var socket = _socket;
            if (socket == null) return;
            try { socket.Shutdown(SocketShutdown.Both); } catch (Exception) { /* not connected */ }
            socket.Close(); // ends a Receive that waits on another thread
        }
    }

    /// <summary>The WebSocket form (the runtime's own client): one binary message is one body.</summary>
    internal sealed class NetWebSocketConnection : NetConnection
    {
        public const string SubProtocol = "ffxmp.v2";
        private readonly ClientWebSocket _socket = new ClientWebSocket();
        private readonly CancellationTokenSource _cut = new CancellationTokenSource();
        private readonly byte[] _chunk = new byte[16 * 1024];

        public NetWebSocketConnection(NetAddress address, int timeoutMs, INetEvents events) : base(address, timeoutMs, events)
        {
            _socket.Options.AddSubProtocol(SubProtocol);
            _socket.Options.KeepAliveInterval = Timeout.InfiniteTimeSpan; // the session pings; the relay charges for these
        }

        protected override void Open()
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_cut.Token))
            {
                limit.CancelAfter(TimeoutMs);
                _socket.ConnectAsync(Address.WebSocketUri, limit.Token).GetAwaiter().GetResult();
            }
            if (_socket.SubProtocol != SubProtocol) throw new NetConnectionException("the relay does not speak " + SubProtocol);
        }

        protected override byte[] ReadBody()
        {
            byte[] whole = null;
            int count = 0;
            while (true)
            {
                var got = _socket.ReceiveAsync(new ArraySegment<byte>(_chunk), _cut.Token).GetAwaiter().GetResult();
                if (got.MessageType == WebSocketMessageType.Close)
                {
                    int code = (int)(got.CloseStatus ?? 0);
                    if (code == 0 || code == 1000) return null;
                    throw new NetConnectionException("the relay closed the connection (" + code + ")");
                }
                if (got.MessageType != WebSocketMessageType.Binary) throw new NetConnectionException("the relay sent a text message");
                if (count + got.Count > MaxBody) throw new NetConnectionException("the relay sent a frame of a wrong size");
                if (whole == null && got.EndOfMessage)
                {
                    whole = new byte[got.Count];
                    Buffer.BlockCopy(_chunk, 0, whole, 0, got.Count);
                    count = got.Count;
                }
                else
                {
                    if (whole == null) whole = new byte[_chunk.Length * 4];
                    if (count + got.Count > whole.Length) Array.Resize(ref whole, Math.Min(MaxBody, Math.Max(whole.Length * 2, count + got.Count)));
                    Buffer.BlockCopy(_chunk, 0, whole, count, got.Count);
                    count += got.Count;
                }
                if (!got.EndOfMessage) { HeardPart(); continue; }
                if (count == 0) throw new NetConnectionException("the relay sent a frame of a wrong size");
                if (whole.Length != count) Array.Resize(ref whole, count);
                return whole;
            }
        }

        protected override void WriteBody(byte[] body)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_cut.Token))
            {
                limit.CancelAfter(WriteTimeoutMs);
                _socket.SendAsync(new ArraySegment<byte>(body), WebSocketMessageType.Binary, true, limit.Token).GetAwaiter().GetResult();
            }
        }

        // a normal closure (1000) ends the session on the relay, as Bye does
        protected override void Goodbye() => _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", _cut.Token).GetAwaiter().GetResult();

        protected override void Cut()
        {
            _cut.Cancel();
            _socket.Abort(); // no Close frame: the relay keeps the session for its grace time
        }
    }
}
