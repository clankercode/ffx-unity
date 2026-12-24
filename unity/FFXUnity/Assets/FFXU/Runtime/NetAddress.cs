// FFXU (lane B595, mp-net): where a relay is. Pure: no socket, no name lookup. In this assembly, not with the rest of the
// network code in FFXU.Modding, because Settings (OptionsPanel) checks what the player types.
using System;
using System.Globalization;
using System.Net;

namespace FFXU.Modding.Net
{
    /// <summary>How the frame bodies travel: length-prefixed over TCP, or one WebSocket message each.</summary>
    public enum NetScheme { Tcp, Ws, Wss }

    /// <summary>
    /// One relay address: <c>tcp://host[:port]</c>, <c>ws://host[:port]/path</c> or <c>wss://host[:port]/path</c>.
    /// Only the player gives one (the <c>--net-relay</c> flag or the saved setting); a mod never names it, and sees no more
    /// of it than <see cref="Display"/>.
    /// A value that does not parse is an error with a reason, never a silent fallback to another relay.
    /// </summary>
    public sealed class NetAddress
    {
        /// <summary>The relay of a player who has named none.</summary>
        public const string PublicRelay = "wss://ffx-relay.xk.io/ffxmp";
        /// <summary>The relay's own default TCP port (its protocol document, section 1).</summary>
        public const int DefaultTcpPort = 33333;
        internal const int MaxLength = 300;

        public NetScheme Scheme { get; private set; }
        /// <summary>The host's name or number, without the brackets of an IPv6 one.</summary>
        public string Host { get; private set; } = "";
        public int Port { get; private set; }
        /// <summary>The WebSocket path ("" for TCP).</summary>
        public string Path { get; private set; } = "";
        /// <summary>
        /// Whether the address can only reach this machine: a loopback number, or the name <c>localhost</c>, which
        /// <see cref="Fixed"/> turns into one without asking a name server.
        /// </summary>
        public bool Loopback { get; private set; }

        /// <summary>The number to connect to when no name lookup is needed (or allowed: localhost), else null.</summary>
        public IPAddress Fixed { get; private set; }

        /// <summary>
        /// The relay as it may be shown and given to mods: <c>host[:port]</c>, the port only when it is not its scheme's
        /// own. Never the path, which can hold a secret.
        /// </summary>
        public string Display
        {
            get
            {
                string host = Host.IndexOf(':') >= 0 ? "[" + Host + "]" : Host;
                return Port == DefaultPort(Scheme) ? host : host + ":" + Port.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static int DefaultPort(NetScheme scheme) => scheme == NetScheme.Tcp ? DefaultTcpPort : scheme == NetScheme.Ws ? 80 : 443;

        /// <summary>The address as a WebSocket client takes it (localhost already as its number).</summary>
        public Uri WebSocketUri
        {
            get
            {
                string host = Fixed != null ? Fixed.ToString() : Host;
                if (host.IndexOf(':') >= 0) host = "[" + host + "]";
                return new Uri((Scheme == NetScheme.Wss ? "wss://" : "ws://") + host + ":"
                    + Port.ToString(CultureInfo.InvariantCulture) + Path);
            }
        }

        /// <summary>The address in <paramref name="text"/>, or null with <paramref name="why"/>.</summary>
        public static NetAddress Parse(string text, out string why)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) { why = "no relay address"; return null; }
            if (text.Length > MaxLength) { why = "the relay address is too long"; return null; }
            foreach (char c in text)
                if (c <= ' ' || c > '~') { why = "the relay address has a character an address cannot have"; return null; }
            NetScheme scheme;
            int start;
            if (text.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase)) { scheme = NetScheme.Tcp; start = 6; }
            else if (text.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)) { scheme = NetScheme.Wss; start = 6; }
            else if (text.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)) { scheme = NetScheme.Ws; start = 5; }
            else { why = "the relay address must start with tcp://, ws:// or wss://"; return null; }
            string rest = text.Substring(start);
            if (rest.IndexOf('@') >= 0 || rest.IndexOf('?') >= 0 || rest.IndexOf('#') >= 0 || rest.IndexOf('\\') >= 0)
            {
                why = "the relay address takes no user name, query or fragment";
                return null;
            }
            int slash = rest.IndexOf('/');
            string authority = slash < 0 ? rest : rest.Substring(0, slash);
            string path = slash < 0 ? "" : rest.Substring(slash);
            if (scheme == NetScheme.Tcp && path.Length > 0) { why = "a tcp:// relay address takes no path"; return null; }
            if (scheme != NetScheme.Tcp && path.Length < 2) { why = "a ws:// or wss:// relay address needs its path, such as /ffxmp"; return null; }

            string host = authority, port = null;
            if (authority.StartsWith("[", StringComparison.Ordinal))
            {
                int close = authority.IndexOf(']');
                if (close < 0) { why = "the relay address's [ has no ]"; return null; }
                host = authority.Substring(1, close - 1);
                string after = authority.Substring(close + 1);
                if (after.Length > 0 && after[0] != ':') { why = "the relay address's host is not valid"; return null; }
                if (after.Length > 0) port = after.Substring(1);
                if (!IPAddress.TryParse(host, out var six) || six.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
                { why = "the relay address's host is not valid"; return null; }
            }
            else
            {
                int colon = authority.IndexOf(':');
                if (colon >= 0) { host = authority.Substring(0, colon); port = authority.Substring(colon + 1); }
                if (Uri.CheckHostName(host) is not (UriHostNameType.Dns or UriHostNameType.IPv4))
                { why = "the relay address's host is not valid"; return null; }
            }
            int number = DefaultPort(scheme);
            if (port != null && (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out number) || number < 1 || number > 65535))
            { why = "the relay address's port must be 1 to 65535"; return null; }

            IPAddress ip = null;
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) ip = IPAddress.Loopback;
            else if (IPAddress.TryParse(host, out var given)) ip = given;
            why = null;
            return new NetAddress
            {
                Scheme = scheme, Host = host, Port = number, Path = path, Fixed = ip,
                Loopback = ip != null && IPAddress.IsLoopback(ip),
            };
        }
    }
}
