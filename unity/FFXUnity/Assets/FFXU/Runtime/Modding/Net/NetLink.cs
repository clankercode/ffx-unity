// FFXU (lane B595, mp-net): one mod's link to the relay. The session (NetSession) runs on the link's own thread; the game
// thread only puts frames in and takes frames and state changes out, under a lock nobody holds while waiting, so a
// room load, a pause or a slow frame never stops the pings and a slow network never stops a frame.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace FFXU.Modding.Net
{
    /// <summary>A frame body as a Lua string: one character for each byte, 0 to 255.</summary>
    internal static class NetBytes
    {
        /// <summary>Null when a character is over 255.</summary>
        public static byte[] From(string text)
        {
            var body = new byte[text.Length];
            for (int i = 0; i < body.Length; i++)
            {
                char c = text[i];
                if (c > 255) return null;
                body[i] = (byte)c;
            }
            return body;
        }

        public static string Text(byte[] body) => string.Create(body.Length, body, (to, from) =>
        {
            for (int i = 0; i < to.Length; i++) to[i] = (char)from[i];
        });
    }

    public struct NetStats
    {
        public int Ping, Jitter, Queued, QueuedBytes, Waiting, Resumes;
        public long Sent, Received;
    }

    public sealed class NetLink : INetSessionHost, INetEvents
    {
        /// <summary>The inbox's limits: past either the link faults (it never drops a single frame).</summary>
        public const int InboxFrames = 4096, InboxBytes = 4 << 20;
        /// <summary>What a mod may send: under the relay's 300 frames and 1 MiB a second, which would drop the rest.</summary>
        public const int FramesPerSecond = 250, BytesPerSecond = 900 * 1024;
        public const int MaxBody = NetConnection.MaxBody;
        private const int MaxChanges = 64, MaxLogs = 32;

        private readonly struct Change
        {
            public readonly NetState State;
            public readonly string Why;
            public readonly NetInfo Info;
            public Change(NetState state, string why, NetInfo info) { State = state; Why = why; Info = info; }
        }

        private enum Kind { Submit, Close, CloseNow, Opened, Received, Heard, Lost }

        private readonly struct Event
        {
            public readonly Kind Kind;
            public readonly INetConnection From;
            public readonly byte[] Body;
            public readonly string Why;
            public readonly int Session;
            public readonly NetEnd End;
            public Event(Kind kind, INetConnection from = null, byte[] body = null, string why = null, int session = 0, NetEnd end = NetEnd.Broke)
            { Kind = kind; From = from; Body = body; Why = why; Session = session; End = end; }
        }

        private readonly INetDialer _dialer;
        private readonly Func<long> _clock;
        private readonly NetSession _session;
        private readonly bool _threaded;
        private readonly ManualResetEvent _ended = new ManualResetEvent(false);

        // guarded by _gate; Monitor.Pulse wakes the link's thread
        private readonly object _gate = new object();
        private Queue<Event> _events = new Queue<Event>(), _taken = new Queue<Event>();
        private readonly Queue<(int Session, byte[] Body)> _inbox = new Queue<(int, byte[])>();
        private readonly Queue<Change> _changes = new Queue<Change>();
        private readonly Queue<string> _logs = new Queue<string>();
        private int _inboxBytes, _held, _heldBytes, _ping = -1, _jitter = -1, _resumes;
        private long _sent, _received, _offset;
        private bool _hasOffset;

        // the link's thread only
        private INetConnection _connection, _finishing;

        // the game thread only: what the mod has been told so far
        private NetState _state = NetState.Connecting;
        private NetInfo _info = new NetInfo();
        private string _why = "";
        private bool _closing, _noDial;
        private readonly NetBucket _frameRate, _byteRate;

        private static readonly Stopwatch Uptime = Stopwatch.StartNew();

        /// <summary>A link over real sockets, on its own thread.</summary>
        public static NetLink Open(NetAddress address, NetHello hello)
        {
            var random = new Random();
            // + 1: a time of 0 would read as "never"
            return new NetLink(new NetDialer(address), hello, () => Uptime.ElapsedMilliseconds + 1, random.NextDouble, true);
        }

        /// <summary>Not <paramref name="threaded"/> (the tests): nothing runs until <see cref="Pump"/> is called.</summary>
        internal NetLink(INetDialer dialer, NetHello hello, Func<long> clock, Func<double> random, bool threaded)
        {
            _dialer = dialer;
            _clock = clock;
            _threaded = threaded;
            long now = clock();
            _frameRate = new NetBucket(FramesPerSecond, FramesPerSecond, now);
            _byteRate = new NetBucket(MaxBody, BytesPerSecond, now);
            _session = new NetSession(hello, this, random, now);
            if (threaded) new Thread(Run) { IsBackground = true, Name = "FFXU net link" }.Start();
            else _session.Start(now);
        }

        // ---- the game thread ----------------------------------------------------------------------------------------

        public NetState State => _state;
        public NetInfo Info => _info;
        public string Why => _why;
        /// <summary>The mod (or the host for it) asked for the end.</summary>
        public bool Closing => _closing;
        /// <summary>Nothing more can be sent: closed, or about to be.</summary>
        public bool Over => _closing || _state == NetState.Closed;

        /// <summary>
        /// Queues one frame body. Null when taken, else why not: <c>closed</c>, <c>offline</c> (no session yet),
        /// <c>type</c>, <c>size</c>, <c>rate</c> or <c>full</c> (the relay has not confirmed the last 4096 frames or 4 MiB).
        /// While the link resumes, frames are taken and go out in order once it is back.
        /// </summary>
        public string Send(byte[] body)
        {
            string refused = Refusal(body.Length == 0 ? -1 : body[0], body.Length);
            if (refused != null) return refused;
            lock (_gate)
            {
                _held++;
                _heldBytes += body.Length;
                _sent++;
                Post(new Event(Kind.Submit, body: body, session: _info.Session));
            }
            _frameRate.Take(1);
            _byteRate.Take(body.Length);
            return null;
        }

        /// <summary>Why <see cref="Send"/> would refuse a body of this type (-1: an empty one) and length now, or null.</summary>
        public string Refusal(int type, int length)
        {
            if (Over) return "closed";
            if (type < 0 || type > 255 || !NetType.ClientCounted((byte)type)) return "type";
            if (length > MaxBody) return "size";
            if (_state == NetState.Connecting) return "offline";
            long now = _clock();
            if (!_frameRate.Has(1, now) || !_byteRate.Has(length, now)) return "rate";
            lock (_gate) return _held >= NetSession.RingFrames || _heldBytes + length > NetSession.RingBytes ? "full" : null;
        }

        /// <summary>The oldest received body of the session the mod knows, or null. A closed link still gives what came
        /// before its end.</summary>
        public byte[] Take()
        {
            lock (_gate)
            {
                while (_inbox.Count > 0)
                {
                    int session = _inbox.Peek().Session;
                    if (session > _info.Session) return null; // the mod hears of its session first
                    byte[] body = _inbox.Dequeue().Body;
                    _inboxBytes -= body.Length;
                    if (session == _info.Session) return body; // an older session's ids mean nothing now
                }
                return null;
            }
        }

        /// <summary>The next state change the mod has not been told, applied to <see cref="State"/> and
        /// <see cref="Info"/>. False when there is none.</summary>
        public bool NextChange()
        {
            lock (_gate)
            {
                if (_changes.Count == 0) return false;
                var c = _changes.Dequeue();
                _state = c.State;
                _why = c.Why ?? "";
                _info = c.Info;
                return true;
            }
        }

        public bool NextLog(out string text)
        {
            lock (_gate) { text = _logs.Count > 0 ? _logs.Dequeue() : null; return text != null; }
        }

        public NetStats Stats()
        {
            lock (_gate)
                return new NetStats
                {
                    Ping = _ping, Jitter = _jitter, Queued = _held, QueuedBytes = _heldBytes, Waiting = _inbox.Count,
                    Resumes = _resumes, Sent = _sent, Received = _received,
                };
        }

        /// <summary>The relay's clock now, in ms, as estimated; false before the first session.</summary>
        public bool ServerNow(out double ms)
        {
            lock (_gate) { ms = _clock() + _offset; return _hasOffset; }
        }

        /// <summary>
        /// Ends the link: queued frames, then Bye. Returns at once; the state follows. A link whose connection is gone may
        /// make one more for its Bye, unless it <paramref name="mayDial"/> no more (also said later, of a closing link).
        /// </summary>
        public void Close(string why, bool mayDial = true)
        {
            if (_closing && (mayDial || _noDial)) return;
            _closing = true;
            _noDial = !mayDial;
            lock (_gate) Post(new Event(mayDial ? Kind.Close : Kind.CloseNow, why: why));
        }

        /// <summary>Waits until a closed link has said goodbye, at most <paramref name="ms"/> (only when the game quits).</summary>
        public bool WaitEnd(int ms) => !_threaded || _ended.WaitOne(ms);

        // ---- the link's thread --------------------------------------------------------------------------------------

        private void Post(Event e) { _events.Enqueue(e); Monitor.Pulse(_gate); }

        private void Run()
        {
            try
            {
                _session.Start(_clock());
                while (true)
                {
                    Pump();
                    if (_session.Over) return;
                    lock (_gate)
                        if (_events.Count == 0) Monitor.Wait(_gate, _session.Pacing ? 5 : 50);
                }
            }
            catch (Exception e)
            {
                _connection?.Drop();
                Changed(NetState.Closed, "the link failed (" + e.GetType().Name + ")", _info);
            }
            finally
            {
                _finishing?.WaitClosed(1500); // its own limits are shorter
                _ended.Set();
            }
        }

        /// <summary>One round of the link: what arrived, then what is due.</summary>
        internal void Pump()
        {
            lock (_gate) (_events, _taken) = (_taken, _events);
            while (_taken.Count > 0)
            {
                var e = _taken.Dequeue();
                long now = _clock();
                if (e.Kind == Kind.Submit) { _session.Submit(e.Session, e.Body, now); continue; }
                if (e.Kind == Kind.Close || e.Kind == Kind.CloseNow) { _session.Close(e.Why, now, e.Kind == Kind.Close); continue; }
                if (e.From != _connection || _connection == null) continue; // from a connection given up before
                switch (e.Kind)
                {
                    case Kind.Opened: _session.Opened(now); break;
                    case Kind.Received: _session.Received(e.Body, now); break;
                    case Kind.Heard: _session.Heard(now); break;
                    case Kind.Lost: _connection = null; _session.Lost(e.Why, now, e.End); break;
                }
            }
            _session.Tick(_clock());
            lock (_gate)
            {
                _ping = _session.PingMs;
                _jitter = _session.JitterMs;
                if (_session.HasOffset) { _hasOffset = true; _offset = _session.ServerOffset; }
            }
        }

        void INetSessionHost.Dial(int timeoutMs)
        {
            _connection?.Drop();
            _connection = _dialer.Dial(timeoutMs, this);
        }

        void INetSessionHost.Write(byte[] body) => _connection?.Write(body);
        void INetSessionHost.Finish() { _finishing = _connection; _connection?.Finish(); _connection = null; }
        void INetSessionHost.Drop() { _connection?.Drop(); _connection = null; }

        bool INetSessionHost.Deliver(int session, byte[] body)
        {
            lock (_gate)
            {
                if (_inbox.Count >= InboxFrames || _inboxBytes + body.Length > InboxBytes) return false;
                _inbox.Enqueue((session, body));
                _inboxBytes += body.Length;
                _received++;
                return true;
            }
        }

        void INetSessionHost.Released(int frames, int bytes) { lock (_gate) { _held -= frames; _heldBytes -= bytes; } }
        void INetSessionHost.Changed(NetState state, string why, NetInfo info) => Changed(state, why, info);

        private void Changed(NetState state, string why, NetInfo info)
        {
            lock (_gate)
            {
                if (_changes.Count >= MaxChanges) _changes.Dequeue(); // nobody listens: the newest matter
                _changes.Enqueue(new Change(state, why, info));
                if (state == NetState.Up && why == NetSession.ResumedWhy) _resumes++;
            }
        }

        void INetSessionHost.Log(string text) { lock (_gate) if (_logs.Count < MaxLogs) _logs.Enqueue(text); }

        // from the connection's threads
        void INetEvents.Opened(INetConnection from) { lock (_gate) Post(new Event(Kind.Opened, from)); }
        void INetEvents.Received(INetConnection from, byte[] body) { lock (_gate) Post(new Event(Kind.Received, from, body)); }
        void INetEvents.Heard(INetConnection from) { lock (_gate) Post(new Event(Kind.Heard, from)); }
        void INetEvents.Lost(INetConnection from, string why, NetEnd end) { lock (_gate) Post(new Event(Kind.Lost, from, why: why, end: end)); }
    }
}
