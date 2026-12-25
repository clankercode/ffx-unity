// FFXU (lane B595, mp-net): the relay's wire format as far as the host needs it (the relay's protocol document,
// sections 1, 2 and 5): message ids, which of them are counted for a resume, and the bodies of the session messages.
// Everything else is opaque here: a mod writes and reads those bodies itself. Written from the protocol document.
using System;
using System.Text;

namespace FFXU.Modding.Net
{
    /// <summary>A frame body that does not decode. The text never holds the body's bytes (one of them is a secret).</summary>
    public sealed class NetFormatException : Exception
    {
        public NetFormatException(string message) : base(message) { }
    }

    /// <summary>The message ids the host itself sends or reads.</summary>
    public static class NetType
    {
        public const byte Hello = 0x01, Ping = 0x07, ReportPing = 0x0D, Resume = 0x0E, Ack = 0x0F, Bye = 0x10, ReportLink = 0x11, Admin = 0x16;
        public const byte Welcome = 0x81, Pong = 0x8A, Error = 0x8B, Resumed = 0x8F, ResumeDone = 0x90, ResumeFailed = 0x91, ServerAck = 0x92;

        /// <summary>
        /// Whether a client message takes a place in the counted stream (protocol section 5). These are also exactly
        /// the messages a mod may send: the uncounted ones belong to the host (Hello, Ping, ReportPing, Resume, Ack, Bye,
        /// ReportLink) or to the relay's operator (Admin, which carries a key), and an unknown id would end the connection.
        /// </summary>
        public static bool ClientCounted(byte type) =>
            type >= 0x02 && type <= 0x06 || type >= 0x08 && type <= 0x0C || type >= 0x12 && type <= 0x15 || type >= 0x17 && type <= 0x19;

        /// <summary>Whether a server message takes a place in the counted stream.</summary>
        public static bool ServerCounted(byte type) =>
            type >= 0x83 && type <= 0x89 || type == 0x8C || type == 0x8D || type == 0x93 || type == 0x95 || type == 0x96
            || type == 0x98 || type == 0x99 || type >= 0x9B && type <= 0x9E;

        /// <summary>A server message that goes to the mod though it is not counted: RoomList, Error, PingTable, LinkTable,
        /// WhoList, AdminDone.</summary>
        public static bool ServerUncounted(byte type) =>
            type == 0x82 || type == Error || type == 0x8E || type == 0x94 || type == 0x97 || type == 0x9A;
    }

    /// <summary>What the mod asks to be on the relay.</summary>
    public sealed class NetHello
    {
        public const uint Chat = 1, Boot = 2, Handover = 4, KnownFeatures = Chat | Boot | Handover;
        public const int MaxNameCharacters = 24;

        public string Name = "";
        public uint Color = 0x4FC3F7FF;
        public uint Features = Boot;
        public string Client = "ffxu";

        /// <summary>Why the relay would refuse <paramref name="name"/>, or null: 1 to 24 characters (Unicode scalar values),
        /// no control characters.</summary>
        public static string BadName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "the name is empty";
            int count = 0;
            for (int i = 0; i < name.Length; i++, count++)
            {
                char c = name[i];
                if (c < 0x20 || c >= 0x7F && c <= 0x9F) return "the name has a control character";
                if (!char.IsSurrogate(c)) continue;
                if (!char.IsHighSurrogate(c) || i + 1 >= name.Length || !char.IsLowSurrogate(name[i + 1])) return "the name has half a character";
                i++;
            }
            return count > MaxNameCharacters ? "the name is over " + MaxNameCharacters + " characters" : null;
        }
    }

    /// <summary>The relay's answer to a Hello. The token stays in here and in the session: it is a secret.</summary>
    internal sealed class NetWelcome
    {
        public uint PlayerId, GraceMs, Features;
        public ulong ServerMs, Boot;
        public string Motd = "", Handle = "";
        public byte[] Token;
    }

    /// <summary>Little-endian fields into a growing buffer.</summary>
    internal sealed class NetWriter
    {
        private byte[] _data = new byte[64];
        private int _count;

        public NetWriter(byte type) => U8(type);

        private void Room(int more)
        {
            if (_count + more > _data.Length) Array.Resize(ref _data, Math.Max(_data.Length * 2, _count + more));
        }

        public NetWriter U8(byte v) { Room(1); _data[_count++] = v; return this; }
        public NetWriter U16(ushort v) => U8((byte)v).U8((byte)(v >> 8));
        public NetWriter U32(uint v) => U16((ushort)v).U16((ushort)(v >> 16));
        public NetWriter U64(ulong v) => U32((uint)v).U32((uint)(v >> 32));
        public NetWriter Raw(byte[] v) { Room(v.Length); Buffer.BlockCopy(v, 0, _data, _count, v.Length); _count += v.Length; return this; }

        public NetWriter Str(string v)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(v);
            if (utf8.Length > 1024) throw new NetFormatException("a text is over 1024 bytes");
            return U16((ushort)utf8.Length).Raw(utf8);
        }

        public byte[] Body()
        {
            var body = new byte[_count];
            Buffer.BlockCopy(_data, 0, body, 0, _count);
            return body;
        }
    }

    /// <summary>Little-endian fields out of a body; strict: a short or over-long body is an error.</summary>
    internal struct NetReader
    {
        private static readonly UTF8Encoding Strict = new UTF8Encoding(false, true);
        private readonly byte[] _data;
        private int _at;

        /// <summary>Starts after the type byte.</summary>
        public NetReader(byte[] body) { _data = body; _at = 1; }

        private int Take(int count)
        {
            if (_data.Length - _at < count) throw new NetFormatException("a message is short");
            int at = _at;
            _at += count;
            return at;
        }

        public byte U8() => _data[Take(1)];
        public ushort U16() { int i = Take(2); return (ushort)(_data[i] | _data[i + 1] << 8); }
        public uint U32() { uint low = U16(); return low | (uint)U16() << 16; }
        public ulong U64() { ulong low = U32(); return low | (ulong)U32() << 32; }

        public byte[] Raw(int count)
        {
            int i = Take(count);
            var v = new byte[count];
            Buffer.BlockCopy(_data, i, v, 0, count);
            return v;
        }

        public string Str(int most = 1024)
        {
            int n = U16();
            if (n > most) throw new NetFormatException("a text is over its limit");
            int i = Take(n);
            try { return Strict.GetString(_data, i, n); }
            catch (ArgumentException) { throw new NetFormatException("a text is not UTF-8"); }
        }

        /// <summary>The bytes not read yet.</summary>
        public int Left => _data.Length - _at;

        public void End() { if (_at != _data.Length) throw new NetFormatException("a message has trailing bytes"); }
    }

    /// <summary>The bodies of the messages the host owns.</summary>
    internal static class NetBodies
    {
        public const ushort Protocol = 2;
        public const int TokenBytes = 16, MaxHandleBytes = 128;

        public static byte[] Hello(NetHello h) =>
            new NetWriter(NetType.Hello).U16(Protocol).Str(h.Name).U32(h.Color).Str(h.Client).U32(h.Features).Body();

        public static byte[] Resume(uint playerId, byte[] token, ulong rx) =>
            new NetWriter(NetType.Resume).U16(Protocol).U32(playerId).Raw(token).U64(rx).Body();

        public static byte[] Ping(ulong clientMs) => new NetWriter(NetType.Ping).U64(clientMs).Body();
        public static byte[] Ack(ulong rx) => new NetWriter(NetType.Ack).U64(rx).Body();
        public static byte[] Bye() => new[] { NetType.Bye };
        public static byte[] ReportLink(ushort ping, ushort jitter, byte flags) =>
            new NetWriter(NetType.ReportLink).U16(ping).U16(jitter).U8(flags).Body();

        public static NetWelcome ReadWelcome(byte[] body)
        {
            var r = new NetReader(body);
            if (r.U16() != Protocol) throw new NetFormatException("the relay speaks another protocol version");
            var w = new NetWelcome { PlayerId = r.U32(), ServerMs = r.U64(), Motd = r.Str(), Token = r.Raw(TokenBytes),
                GraceMs = r.U32(), Features = r.U32(), Handle = r.Str(MaxHandleBytes) };
            if ((w.Features & NetHello.Boot) != 0)
            {
                w.Boot = r.U64();
                if (w.Boot == 0) throw new NetFormatException("the relay's boot id is 0");
            }
            r.End();
            if (w.PlayerId == 0 || w.PlayerId == uint.MaxValue) throw new NetFormatException("the relay gave no player id");
            return w;
        }

        public static (ulong ClientMs, ulong ServerMs) ReadPong(byte[] body)
        {
            var r = new NetReader(body);
            var v = (r.U64(), r.U64());
            r.End();
            return v;
        }

        public static (ushort Code, string Message) ReadError(byte[] body)
        {
            var r = new NetReader(body);
            var v = (r.U16(), r.Str());
            r.End();
            return v;
        }

        public static (uint PlayerId, ulong ServerMs, ulong Rx, ulong From, uint Count) ReadResumed(byte[] body)
        {
            var r = new NetReader(body);
            var v = (r.U32(), r.U64(), r.U64(), r.U64(), r.U32());
            r.End();
            return v;
        }

        /// <summary>The one u64 of a ResumeDone or a server Ack.</summary>
        public static ulong ReadCount(byte[] body)
        {
            var r = new NetReader(body);
            ulong v = r.U64();
            r.End();
            return v;
        }

        public static byte ReadResumeFailed(byte[] body)
        {
            var r = new NetReader(body);
            byte v = r.U8();
            r.End();
            return v;
        }
    }
}
