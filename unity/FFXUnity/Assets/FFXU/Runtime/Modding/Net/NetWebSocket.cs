// FFXU (lane B595, mp-net): the WebSocket client side of RFC 6455, as far as the relay needs it: one binary message is one
// frame body, no extensions. The runtime's own ClientWebSocket is not used: under Mono it ignores its cancellation while
// it waits for the HTTP upgrade or the TLS handshake, and its Abort leaves that socket open, so a peer that takes the
// connection and says nothing would keep a thread and a socket until it goes away. Here the socket is ours to close.
using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace FFXU.Modding.Net
{
    /// <summary>The WebSocket form, over TCP (<c>ws</c>) or TLS (<c>wss</c>, with the system's certificate check).</summary>
    internal sealed class NetWebSocketConnection : NetSocketConnection
    {
        public const string SubProtocol = "ffxmp.v2";
        private const string AcceptSalt = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"; // RFC 6455, section 1.3
        private const string NotWebSocket = "the relay did not answer as a WebSocket";
        private const string BadFraming = "the relay broke the WebSocket framing";
        private const string BadSize = "the relay sent a frame of a wrong size";
        private const int MaxControl = 125;

        private enum Op { More = 0, Text = 1, Binary = 2, Close = 8, Ping = 9, Pong = 10 }

        private Stream _stream;
        private readonly RNGCryptoServiceProvider _random = new RNGCryptoServiceProvider();
        private readonly byte[] _mask = new byte[4]; // the writer's
        private readonly byte[] _in = new byte[16 * 1024]; // the reader's: what arrived and is not used yet; also the most an answer's head may be
        private int _at, _end;

        public NetWebSocketConnection(NetAddress address, int timeoutMs, INetEvents events) : base(address, timeoutMs, events) { }

        // ---- the upgrade --------------------------------------------------------------------------------------------

        protected override void Open()
        {
            Connect();
            _stream = new NetworkStream(Socket, false);
            if (Address.Scheme == NetScheme.Wss)
            {
                var tls = new SslStream(_stream, false); // no callback: the system decides about the certificate
                tls.AuthenticateAsClient(Address.Host, null, System.Security.Authentication.SslProtocols.Tls12, false);
                _stream = tls;
            }
            var nonce = new byte[16];
            _random.GetBytes(nonce);
            string key = Convert.ToBase64String(nonce);
            var uri = Address.WebSocketUri;
            byte[] ask = Encoding.ASCII.GetBytes("GET " + uri.PathAndQuery + " HTTP/1.1\r\nHost: " + uri.Authority
                + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: " + key
                + "\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Protocol: " + SubProtocol + "\r\n\r\n");
            _stream.Write(ask, 0, ask.Length);
            CheckAnswer(ReadHead(), key);
        }

        /// <summary>The answer's status line and headers; what came after them stays for the first frame.</summary>
        private string ReadHead()
        {
            for (int from = 0; ;)
            {
                for (int i = Math.Max(0, from - 3); i + 3 < _end; i++)
                {
                    if (_in[i] != '\r' || _in[i + 1] != '\n' || _in[i + 2] != '\r' || _in[i + 3] != '\n') continue;
                    _at = i + 4;
                    return Encoding.ASCII.GetString(_in, 0, i);
                }
                from = _end;
                if (_end == _in.Length) throw new NetConnectionException(NotWebSocket);
                int got = _stream.Read(_in, _end, _in.Length - _end);
                if (got <= 0) throw new NetConnectionException("the connection broke");
                _end += got;
            }
        }

        private static void CheckAnswer(string head, string key)
        {
            string[] lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            string status = lines[0];
            if (!status.StartsWith("HTTP/1.1 ", StringComparison.Ordinal) || status.Length < 12
                || !int.TryParse(status.Substring(9, 3), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int code))
                throw new NetConnectionException(NotWebSocket);
            if (code != 101) throw new NetConnectionException("the relay refused the WebSocket (HTTP " + code + ")");
            string upgrade = "", connection = "", accept = "", protocol = "";
            bool extension = false;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) throw new NetConnectionException(NotWebSocket);
                string value = lines[i].Substring(colon + 1).Trim();
                switch (lines[i].Substring(0, colon).ToLowerInvariant())
                {
                    case "upgrade": upgrade = value; break;
                    case "connection": connection += "," + value; break;
                    case "sec-websocket-accept": accept = value; break;
                    case "sec-websocket-protocol": protocol = value; break;
                    case "sec-websocket-extensions": extension |= value.Length > 0; break;
                }
            }
            string expected;
            using (var sha = new SHA1Managed()) // named, not SHA1.Create(): nothing for IL2CPP to look up by name
                expected = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(key + AcceptSalt)));
            bool upgrades = false;
            foreach (string token in connection.Split(',')) upgrades |= string.Equals(token.Trim(), "upgrade", StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(upgrade, "websocket", StringComparison.OrdinalIgnoreCase) || !upgrades || extension
                || !string.Equals(accept, expected, StringComparison.Ordinal))
                throw new NetConnectionException(NotWebSocket);
            if (protocol != SubProtocol) throw new NetConnectionException("the relay does not speak " + SubProtocol);
        }

        // ---- reading ------------------------------------------------------------------------------------------------

        /// <summary>Has <paramref name="count"/> bytes ready at <c>_at</c>. False at an end of the stream between frames.</summary>
        private bool Need(int count, bool mayEnd = false)
        {
            if (_end - _at >= count) return true;
            Buffer.BlockCopy(_in, _at, _in, 0, _end - _at);
            _end -= _at;
            _at = 0;
            while (_end < count)
            {
                int got = _stream.Read(_in, _end, _in.Length - _end);
                if (got <= 0)
                {
                    if (mayEnd && _end == 0) return false;
                    throw new NetConnectionException("the connection broke");
                }
                _end += got;
            }
            return true;
        }

        private void Fill(byte[] into, int at, int count, bool isLast)
        {
            for (int part = 0; count > 0;)
            {
                int got = Math.Min(count, _end - _at);
                if (got > 0) { Buffer.BlockCopy(_in, _at, into, at, got); _at += got; }
                else if ((got = _stream.Read(into, at, count)) <= 0) throw new NetConnectionException("the connection broke");
                at += got;
                count -= got;
                if ((part += got) >= 1024 && (count > 0 || !isLast)) { part = 0; HeardPart(); }
            }
        }

        protected override byte[] ReadBody()
        {
            byte[] whole = null;
            int count = 0;
            while (true)
            {
                if (!Need(2, whole == null)) return null;
                int first = _in[_at], second = _in[_at + 1];
                _at += 2;
                bool last = (first & 0x80) != 0;
                var op = (Op)(first & 0x0F);
                ulong length = (ulong)(second & 0x7F);
                // no extension was agreed, so no reserved bit; and a server never masks
                if ((first & 0x70) != 0 || (second & 0x80) != 0) throw new NetConnectionException(BadFraming);
                if (op >= Op.Close)
                {
                    if (!last || length > MaxControl || op > Op.Pong) throw new NetConnectionException(BadFraming);
                    Need((int)length);
                    var payload = new byte[(int)length];
                    Buffer.BlockCopy(_in, _at, payload, 0, payload.Length);
                    _at += payload.Length;
                    if (op == Op.Close) return Closed(payload);
                    if (op == Op.Ping) Answer(payload);
                    continue;
                }
                if (op == Op.Text) throw new NetConnectionException("the relay sent a text message");
                if (op > Op.Binary || op == Op.Binary == (whole != null)) throw new NetConnectionException(BadFraming);
                if (length >= 126)
                {
                    int bytes = length == 126 ? 2 : 8;
                    Need(bytes);
                    length = 0;
                    for (int i = 0; i < bytes; i++) length = length << 8 | _in[_at++];
                }
                if (length > (ulong)(MaxBody - count)) throw new NetConnectionException(BadSize);
                int n = (int)length;
                if (whole == null) whole = new byte[n];
                else if (count + n > whole.Length) Array.Resize(ref whole, Math.Min(MaxBody, Math.Max(whole.Length * 2, count + n)));
                Fill(whole, count, n, last);
                count += n;
                if (!last) continue;
                if (count == 0) throw new NetConnectionException(BadSize);
                if (whole.Length != count) Array.Resize(ref whole, count);
                return whole;
            }
        }

        /// <summary>The relay's Close: null (an orderly end) for none or 1000; else its code is part of the reason.</summary>
        private static byte[] Closed(byte[] payload)
        {
            int code = payload.Length < 2 ? 0 : payload[0] << 8 | payload[1];
            if (code == 0 || code == 1000) return null;
            throw new NetConnectionException("the relay closed the connection (" + code + ")", code == 1008 ? NetEnd.Refused : NetEnd.Closed);
        }

        // ---- writing ------------------------------------------------------------------------------------------------

        private void WriteFrame(Op op, byte[] payload)
        {
            int n = payload.Length, head = n < 126 ? 2 : n < 65536 ? 4 : 10;
            var frame = new byte[head + 4 + n];
            frame[0] = (byte)(0x80 | (int)op);
            frame[1] = (byte)(0x80 | (head == 2 ? n : head == 4 ? 126 : 127));
            for (int i = head - 1, left = n; i >= 2; i--, left >>= 8) frame[i] = (byte)left;
            _random.GetBytes(_mask);
            Buffer.BlockCopy(_mask, 0, frame, head, 4);
            for (int i = 0; i < n; i++) frame[head + 4 + i] = (byte)(payload[i] ^ _mask[i & 3]);
            _stream.Write(frame, 0, frame.Length);
        }

        protected override void WriteBody(byte[] body) => WriteFrame(Op.Binary, body);
        protected override void WriteAnswer(byte[] payload) => WriteFrame(Op.Pong, payload);
        // a normal closure (1000) ends the session on the relay, as Bye does
        protected override void Goodbye() => WriteFrame(Op.Close, new byte[] { 1000 >> 8, 1000 & 0xFF });
    }
}
