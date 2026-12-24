// FFXU (lane B595, mp-net): one protocol-2 session with the relay (its protocol document, section 5), without a socket or
// a clock of its own: the caller says what arrived and what time it is, and carries out what the session asks for. The
// session outlives a dropped connection: counted frames are kept until the relay has them, and a new connection resumes
// where the old one broke. Used by one thread at a time (NetLink's).
using System;
using System.Collections.Generic;

namespace FFXU.Modding.Net
{
    /// <summary>A link's state, as <c>link:state()</c> names it (in lower case).</summary>
    public enum NetState { Connecting, Up, Quiet, Resuming, Closed }

    /// <summary>What the relay said about this player. No secret is in here: it goes to the mod.</summary>
    public sealed class NetInfo
    {
        public uint PlayerId, Features;
        public string Handle = "", Motd = "", Boot = "";
        /// <summary>The last time the link came up it was the same session, resumed.</summary>
        public bool Resumed;
        /// <summary>Counts the sessions of this link from 1. A higher number: the old one is lost, with its room.</summary>
        public int Session;
    }

    /// <summary>What a session asks of whoever runs it.</summary>
    internal interface INetSessionHost
    {
        /// <summary>Open a connection; the outcome comes back as <c>Opened</c> or <c>Lost</c>.</summary>
        void Dial(int timeoutMs);
        /// <summary>Write one frame body to the open connection.</summary>
        void Write(byte[] body);
        /// <summary>Write what is queued, then close in order: the session is over.</summary>
        void Finish();
        /// <summary>Cut the connection without a goodbye (the relay keeps the session for its grace time).</summary>
        void Drop();
        /// <summary>A frame body for the mod. False when its inbox is full.</summary>
        bool Deliver(int session, byte[] body);
        /// <summary>The relay has <paramref name="frames"/> more of the mod's frames, <paramref name="bytes"/> in all.</summary>
        void Released(int frames, int bytes);
        void Changed(NetState state, string why, NetInfo info);
        void Log(string text);
    }

    /// <summary>A bucket of tokens that refills with time: the frames or bytes that may still go out.</summary>
    internal sealed class NetBucket
    {
        private readonly double _most, _perMs;
        private double _left;
        private long _at;

        public NetBucket(double most, double perSecond, long now) { _most = most; _perMs = perSecond / 1000.0; Reset(now); }
        public void Reset(long now) { _left = _most; _at = now; }

        public bool Has(double amount, long now)
        {
            if (now > _at) { _left = Math.Min(_most, _left + (now - _at) * _perMs); _at = now; }
            return _left >= amount;
        }

        public void Take(double amount) => _left -= amount;
    }

    internal sealed class NetSession
    {
        public const int PingEveryMs = 1000, QuietAfterMs = 5000, DeadAfterMs = 10000, AnswerWithinMs = 5000;
        public const int DialMs = 8000, ResumeDialMs = 3000, MaxFreshRetries = 3;
        /// <summary>A link that stayed up this long starts the waits between its dials again.</summary>
        public const int StableMs = 5000;
        /// <summary>The frames kept until the relay says it has them (its document's client limits).</summary>
        public const int RingFrames = 4096, RingBytes = 4 << 20;
        /// <summary>The reason of the <see cref="NetState.Up"/> that ends a resume.</summary>
        public const string ResumedWhy = "resumed";
        /// <summary>How long a link closed while its connection is gone tries to bring it back, only to say Bye.</summary>
        public const int LeaveWithinMs = 5000;
        private const int BadMessage = 11, NotAllowed = 12;
        private static readonly int[] FreshBackoff = { 250, 500, 1000 }, ResumeBackoff = { 0, 250, 500, 1000, 2000 };

        private enum Step { Waiting, Dialing, Hello, Resume, CatchUp, Live, Closed }

        private readonly NetHello _hello;
        private readonly INetSessionHost _host;
        private readonly Func<double> _random;
        private readonly HashSet<byte> _skipped = new HashSet<byte>();

        // the relay drops frames over 300/s and 1 MiB/s (2 s of burst) but counts them, so a resend must stay under that
        private readonly NetBucket _frames, _bytes;

        // the counted frames the relay may lack: indices _ringFirst .. _tx; _next is the next one to write
        private readonly Queue<byte[]> _ring = new Queue<byte[]>();
        private readonly Queue<byte[]> _unwritten = new Queue<byte[]>();
        private ulong _tx, _rx, _ackedRx;

        private Step _step = Step.Closed;
        private NetState _state = NetState.Closed;
        private byte[] _token; // a secret: never logged, never in an error text, never given to a mod; null: no session
        private uint _graceMs;
        private NetInfo _info = new NetInfo();
        private int _tries;
        private int _short; // links in a row that were lost before they had been up for StableMs
        private long _upAt; // when the link last came up (Step.Live)
        private bool _resuming;
        private bool _leaving; // closed for the mod already; what is left is to say Bye before _leaveBy
        private long _leaveBy;
        private string _notAllowed; // the last message was the relay's Error not_allowed, with this text
        private long _dialAt, _deadline, _heard, _pinged, _lostAt;
        private string _lastWhy = "";

        // the clock's estimate
        private readonly long[] _offsets = new long[8];
        private readonly int[] _trips = new int[16];
        private int _pongs;

        public NetSession(NetHello hello, INetSessionHost host, Func<double> random, long now)
        {
            _hello = hello;
            _host = host;
            _random = random;
            _frames = new NetBucket(500, 280, now);
            _bytes = new NetBucket(1_900_000, 1_000_000, now);
        }

        public NetState State => _state;
        /// <summary>Nothing more to do. Later than <see cref="NetState.Closed"/> when a Bye is still under way.</summary>
        public bool Over => _step == Step.Closed;
        public int Session => _info.Session;
        /// <summary>The last round trip and its spread in ms, or -1 before the first answer.</summary>
        public int PingMs { get; private set; } = -1;
        public int JitterMs { get; private set; } = -1;
        /// <summary>Whether <see cref="ServerOffset"/> is known.</summary>
        public bool HasOffset { get; private set; }
        /// <summary>The relay's clock less ours, in ms.</summary>
        public long ServerOffset { get; private set; }
        /// <summary>Frames wait for the relay's rate limit: tick again soon.</summary>
        public bool Pacing => _unwritten.Count > 0 && Writable;

        private bool Writable => _step == Step.CatchUp || _step == Step.Live;

        public void Start(long now)
        {
            _step = Step.Waiting;
            _state = NetState.Connecting;
            _dialAt = now;
            Tick(now);
        }

        /// <summary>
        /// One frame of the mod's, for session <paramref name="session"/> (one written for a session that is gone is
        /// dropped with it). The caller has checked its type and size and that the ring has room.
        /// </summary>
        public void Submit(int session, byte[] body, long now)
        {
            if (_token == null || session != _info.Session) { _host.Released(1, body.Length); return; }
            _tx++;
            _ring.Enqueue(body);
            _unwritten.Enqueue(body);
            Flush(now);
        }

        private void Flush(long now)
        {
            while (Writable && _unwritten.Count > 0)
            {
                byte[] body = _unwritten.Peek();
                if (!_frames.Has(1, now) || !_bytes.Has(body.Length, now)) return;
                _unwritten.Dequeue();
                Write(body);
            }
        }

        private void Write(byte[] body)
        {
            _frames.Take(1);
            _bytes.Take(body.Length);
            _host.Write(body);
        }

        public void Tick(long now)
        {
            if (_leaving && !Over && now >= _leaveBy) { End("", false); return; }
            switch (_step)
            {
                case Step.Waiting:
                    if (_resuming && now - _lostAt >= _graceMs) { End("the relay did not come back in time" + Because(), false); return; }
                    if (now < _dialAt) return;
                    _step = Step.Dialing;
                    int most = _resuming ? ResumeDialMs : DialMs;
                    _deadline = now + most + 1000; // the dialer keeps its own time; this only backs it up
                    _host.Dial(most);
                    return;
                case Step.Dialing:
                    if (now >= _deadline) { _host.Drop(); Lost("the relay did not answer", now); }
                    return;
                case Step.Hello:
                case Step.Resume:
                    if (now >= _deadline) { _host.Drop(); Lost("the relay did not answer", now); }
                    return;
                case Step.CatchUp:
                case Step.Live:
                    if (now - _heard >= DeadAfterMs) { _host.Drop(); Lost("the relay went silent", now); return; }
                    if (_state == NetState.Up && now - _heard >= QuietAfterMs) Say(NetState.Quiet, "nothing heard for 5 s");
                    if (now - _pinged >= PingEveryMs) Ping(now);
                    Flush(now);
                    return;
            }
        }

        private void Ping(long now)
        {
            _pinged = now;
            Write(NetBodies.Ping((ulong)now));
            if (_rx == _ackedRx) return;
            _ackedRx = _rx;
            Write(NetBodies.Ack(_rx));
        }

        public void Opened(long now)
        {
            if (_step != Step.Dialing) return;
            _frames.Reset(now); // the relay counts each connection's rate by itself
            _bytes.Reset(now);
            if (_resuming)
            {
                _step = Step.Resume;
                _deadline = now + AnswerWithinMs;
                Write(NetBodies.Resume(_info.PlayerId, _token, _rx));
            }
            else SayHello(now);
        }

        private void SayHello(long now)
        {
            _step = Step.Hello;
            _deadline = now + AnswerWithinMs;
            Write(NetBodies.Hello(_hello));
        }

        /// <summary>The connection failed to open, or broke.</summary>
        public void Lost(string why, long now, NetEnd end = NetEnd.Broke)
        {
            if (_step == Step.Closed || _step == Step.Waiting) return;
            // put out (an operator's kick or ban): the Error not_allowed is the last message before the relay's own close.
            // Coming back would undo it, so the player decides
            string putOut = end != NetEnd.Broke && Writable ? _notAllowed : null;
            if (putOut != null) { End("the relay ended the link: " + putOut, false); return; }
            if (end == NetEnd.Refused) { End(why, false); return; }
            _notAllowed = null;
            _lastWhy = why;
            if (Writable)
            {
                if (_graceMs == 0) { Fresh(why, now); return; }
                _resuming = true;
                _lostAt = now; // the relay's grace time starts again with each connection it accepted
                if (_step == Step.Live) _tries = ShortLinks(now);
                if (_state != NetState.Resuming) Say(NetState.Resuming, why);
            }
            if (_resuming) Wait(ResumeBackoff[Math.Min(_tries, ResumeBackoff.Length - 1)], now);
            else if (_tries >= MaxFreshRetries) End("could not connect" + Because(), false);
            else Wait(FreshBackoff[_tries], now);
        }

        /// <summary>
        /// The link ends now: how many before it in a row did not hold. Each one more makes the next wait longer, so a relay
        /// that takes every connection and closes it is not dialled in a busy loop; one link that held starts again from none.
        /// </summary>
        private int ShortLinks(long now)
        {
            if (_step == Step.Live && now - _upAt >= StableMs) _short = 0;
            int before = _short;
            _short = Math.Min(_short + 1, ResumeBackoff.Length - 1);
            return before;
        }

        private string Because() => _lastWhy.Length == 0 ? "" : ": " + _lastWhy;

        private void Wait(int ms, long now)
        {
            _tries++;
            _step = Step.Waiting;
            _dialAt = now + (long)(ms * (0.8 + 0.4 * _random()));
        }

        /// <summary>The session is gone: forget it and dial for a new one.</summary>
        private void Fresh(string why, long now)
        {
            int wait = Math.Max(FreshBackoff[FreshBackoff.Length - 1], ResumeBackoff[ShortLinks(now)]);
            Forget();
            _lastWhy = why;
            _tries = 0;
            Say(NetState.Connecting, why);
            Wait(wait, now); // never a busy loop against a relay that keeps ending sessions
        }

        private void Forget()
        {
            int bytes = 0;
            foreach (byte[] body in _ring) bytes += body.Length;
            if (_ring.Count > 0) _host.Released(_ring.Count, bytes);
            _ring.Clear();
            _unwritten.Clear();
            _tx = _rx = _ackedRx = 0;
            _token = null;
            _graceMs = 0;
            _resuming = false;
            _pongs = 0;
            HasOffset = false;
            PingMs = JitterMs = -1;
        }

        /// <summary>A part of a long message arrived: the relay is there.</summary>
        public void Heard(long now)
        {
            if (!Writable) return;
            _heard = now;
            if (_state == NetState.Quiet) Say(NetState.Up, "heard again");
        }

        public void Received(byte[] body, long now)
        {
            if (_step == Step.Closed || _step == Step.Waiting || _step == Step.Dialing || body.Length == 0) return;
            _heard = now;
            try { Read(body, now); }
            catch (NetFormatException e)
            {
                _host.Log("a message from the relay does not decode (type 0x" + body[0].ToString("x2") + "): " + e.Message);
                End("the relay sent a message FFXU cannot read: " + e.Message, true);
            }
        }

        private void Read(byte[] body, long now)
        {
            byte type = body[0];
            if (_step == Step.Hello)
            {
                if (type == NetType.Welcome) Welcomed(NetBodies.ReadWelcome(body), now);
                else if (type == NetType.Error) End("the relay refused: " + NetBodies.ReadError(body).Message, false);
                else throw new NetFormatException("it is not an answer to Hello");
                return;
            }
            if (_step == Step.Resume)
            {
                if (type == NetType.Resumed) Resumed(body, now);
                else if (_leaving) End("", false); // no session any more: that is what was wanted
                else if (type == NetType.ResumeFailed)
                {
                    // the relay waits for a Hello on this same connection
                    string why = "the session could not be resumed: " + FailedText(NetBodies.ReadResumeFailed(body));
                    Forget();
                    _tries = 0;
                    Say(NetState.Connecting, why);
                    SayHello(now);
                }
                else if (type == NetType.Error) End("the relay refused: " + NetBodies.ReadError(body).Message, false);
                else throw new NetFormatException("it is not an answer to Resume");
                return;
            }
            _notAllowed = null;
            if (NetType.ServerCounted(type))
            {
                if (!_host.Deliver(_info.Session, body)) { End("inbox full", true); return; }
                _rx++;
            }
            else if (NetType.ServerUncounted(type))
            {
                if (!_host.Deliver(_info.Session, body)) { End("inbox full", true); return; }
                if (type == NetType.Error)
                {
                    var error = NetBodies.ReadError(body);
                    // the relay ends the session after bad_message (a mod sent it something it cannot read): say so
                    // and stay closed, since the same message would only end the next session too
                    if (error.Code == BadMessage) { End("the relay ended the link: " + error.Message, false); return; }
                    if (error.Code == NotAllowed) _notAllowed = error.Message;
                }
            }
            else if (type == NetType.Pong) Ponged(body, now);
            else if (type == NetType.ServerAck) { if (!Acked(NetBodies.ReadCount(body))) Broken("the relay counted more frames than were sent", now); }
            else if (type == NetType.ResumeDone && _step == Step.CatchUp)
            {
                if (NetBodies.ReadCount(body) != _rx) { Broken("frames went missing in the resume", now); return; }
                _step = Step.Live;
                _upAt = now;
                _resuming = false;
                _tries = 0;
                _info = With(_info, true);
                Say(NetState.Up, ResumedWhy);
            }
            else if (_skipped.Add(type)) _host.Log("skipped a message of an unknown type (0x" + type.ToString("x2") + ")");
            if (_state == NetState.Quiet) Say(NetState.Up, "heard again");
        }

        private static string FailedText(byte reason) => reason switch
        {
            1 => "the relay does not know it",
            2 => "it took too long",
            3 => "too much was missed",
            4 => "the counts do not match",
            5 => "removed from the room",
            _ => "reason " + reason,
        };

        private static NetInfo With(NetInfo i, bool resumed) => new NetInfo
        {
            PlayerId = i.PlayerId, Features = i.Features, Handle = i.Handle, Motd = i.Motd, Boot = i.Boot, Session = i.Session, Resumed = resumed,
        };

        private void Welcomed(NetWelcome w, long now)
        {
            _token = w.Token;
            _graceMs = w.GraceMs;
            _info = new NetInfo
            {
                PlayerId = w.PlayerId, Features = w.Features, Handle = w.Handle, Motd = w.Motd,
                Boot = w.Boot == 0 ? "" : w.Boot.ToString("x16"), Session = _info.Session + 1,
            };
            _step = Step.Live;
            _upAt = now;
            _tries = 0;
            HasOffset = true;
            ServerOffset = (long)w.ServerMs - now;
            Say(NetState.Up, "connected");
            Ping(now);
        }

        private void Resumed(byte[] body, long now)
        {
            var r = NetBodies.ReadResumed(body);
            if (r.PlayerId != _info.PlayerId || r.From != _rx + 1 || !Acked(r.Rx))
            {
                if (_leaving) SayBye();
                else Broken("the resume's counts do not match", now);
                return;
            }
            // what is left in the ring goes out again, in order
            _unwritten.Clear();
            foreach (byte[] kept in _ring) _unwritten.Enqueue(kept);
            _ackedRx = _rx;
            _step = Step.CatchUp;
            if (!_leaving) Ping(now);
            Flush(now);
            if (_leaving) SayBye();
        }

        /// <summary>The relay has the first <paramref name="count"/> counted frames. False when that cannot be.</summary>
        private bool Acked(ulong count)
        {
            ulong first = _tx - (ulong)_ring.Count; // the frames released before
            if (count > _tx || count < first) return count < first && _step != Step.Resume; // an old Ack is harmless; a resume below the ring is not
            int frames = 0, bytes = 0;
            for (; first < count; first++, frames++) bytes += _ring.Dequeue().Length;
            if (frames > 0) _host.Released(frames, bytes);
            // an acknowledged frame was written: _unwritten holds only the newest
            while (_unwritten.Count > _ring.Count) _unwritten.Dequeue();
            return true;
        }

        /// <summary>The two sides disagree about the stream: end this session and start another.</summary>
        private void Broken(string why, long now)
        {
            _host.Log("the session cannot go on: " + why);
            Write(NetBodies.Bye());
            _host.Finish();
            Fresh(why, now);
        }

        private void Ponged(byte[] body, long now)
        {
            var (sent, server) = NetBodies.ReadPong(body);
            if (sent > (ulong)now || (ulong)now - sent > 60000) return;
            int trip = (int)((ulong)now - sent);
            _offsets[_pongs % _offsets.Length] = (long)server - ((long)sent + trip / 2);
            _trips[_pongs % _trips.Length] = trip;
            _pongs++;
            int n = Math.Min(_pongs, _offsets.Length);
            var offsets = new long[n];
            Array.Copy(_offsets, offsets, n);
            Array.Sort(offsets);
            ServerOffset = offsets[n / 2];
            HasOffset = true;
            n = Math.Min(_pongs, _trips.Length);
            var trips = new int[n];
            Array.Copy(_trips, trips, n);
            Array.Sort(trips);
            PingMs = trip;
            JitterMs = trips[Math.Min(n - 1, (int)Math.Ceiling(n * 0.95) - 1)] - trips[(n - 1) / 2];
            Write(NetBodies.ReportLink((ushort)Math.Min(trip, 0xFFFE), (ushort)Math.Min(JitterMs, 0xFFFE), 0));
        }

        /// <summary>
        /// The mod is done: what still waits goes out as far as the relay's rate allows, then Bye. While the connection is
        /// gone the relay holds the player's place, so the link is <see cref="NetState.Closed"/> for the mod at once and
        /// goes on for a short time to resume and say Bye; not when it <paramref name="mayDial"/> no more.
        /// </summary>
        public void Close(string why, long now, bool mayDial = true)
        {
            if (_step == Step.Closed) return;
            if (_leaving) { if (!mayDial) End("", false); return; }
            if (!_resuming || Writable || !mayDial) { Flush(now); End(why, true); return; }
            Say(NetState.Closed, why);
            _leaving = true;
            _leaveBy = now + LeaveWithinMs;
            _tries = 1; // the wait before a second try
            if (_step == Step.Waiting) { _dialAt = now; Tick(now); }
        }

        private void End(string why, bool bye)
        {
            if (bye && Writable) SayBye();
            else
            {
                _host.Drop();
                _step = Step.Closed;
                Forget();
            }
            Say(NetState.Closed, why);
        }

        private void SayBye()
        {
            Write(NetBodies.Bye());
            _host.Finish();
            _step = Step.Closed;
            Forget();
        }

        private void Say(NetState state, string why)
        {
            if (_leaving) return; // the mod heard its last word
            _state = state;
            _host.Changed(state, why, _info);
        }
    }
}
