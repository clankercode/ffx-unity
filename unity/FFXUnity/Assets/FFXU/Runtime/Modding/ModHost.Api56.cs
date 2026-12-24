// FFXU (lane B595, mp-net): mod API 56 — `ffxu.net`, one link to a multiplayer relay. Two keys open it: the mod asks
// (`net = true` in mod.toml) and the player allows (Settings › Mods › "Allow network mods", off by default). The mod
// never names an address: the relay is the player's (NetGate).
using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>What API 56 asks of the runtime. A services object without it has no network.</summary>
    public interface IModNet
    {
        /// <summary>Settings › Mods › "Allow network mods" (or <c>--allow-network-mods</c> for one run).</summary>
        bool NetworkModsAllowed { get; }
        /// <summary>The relay this run may reach, or null with why there is none.</summary>
        Net.NetAddress NetRelay(out string why);
    }

    public sealed partial class ModHost
    {
        public const string NetNotAsked = "the mod's mod.toml does not say net = true";
        public const string NetStopped = "the mod has stopped";
        public const string NetMissing = "the network is not available here";
        public const string NetOff = "network mods are off (Settings › Mods › Allow network mods)";

        /// <summary>Why <paramref name="m"/> may not use the network now, or null: its mod.toml must ask
        /// (<c>net = true</c>), the player must allow network mods, and the run must have a relay it may reach.</summary>
        internal string NetRefusal(Mod m)
        {
            // code of a mod can outlive its stop: another mod's condition, called by it, may have failed one of its own
            if (!m.Running || m.Script == null) return NetStopped;
            if (!m.Manifest.Net) return NetNotAsked;
            if (_services is not IModNet net) return NetMissing;
            if (!net.NetworkModsAllowed) return NetOff;
            return net.NetRelay(out string why) == null ? why : null;
        }

        /// <summary>How long a mod waits between two <c>ffxu.net.connect</c>: each one starts a thread and dials.</summary>
        internal const double NetConnectEverySeconds = 1;
        /// <summary>The most frames and bytes one <c>link:poll</c> gives (always at least one frame).</summary>
        public const int NetPollFrames = 64, NetPollBytes = 1 << 20;
        private static readonly string[] NetStateNames = { "connecting", "up", "quiet", "resuming", "closed" };

        /// <summary>Opens a link (a field, for the tests' links without sockets).</summary>
        internal Func<Net.NetAddress, Net.NetHello, Net.NetLink> NetOpen = Net.NetLink.Open;
        /// <summary>Links whose mod is done with them, still saying goodbye on their own threads.</summary>
        private readonly List<Net.NetLink> _netEnding = new List<Net.NetLink>();

        public sealed partial class Mod
        {
            /// <summary>API 56: the mod's one link, or null.</summary>
            internal Net.NetLink NetLink;
            /// <summary>The relay of <see cref="NetLink"/>, as it may be shown.</summary>
            internal string NetLinkRelay;
            internal double NetNextConnect;
        }

        /// <summary>Adds API 56 (<c>ffxu.net</c>) to an API 56+ mod's <c>ffxu</c>.</summary>
        private void Api56(Mod m, Table ffxu)
        {
            var net = new Table(m.Script);
            net.Set("allowed", DynValue.NewCallback((c, a) => { m.Budget.Charge(4); return Answer(NetRefusal(m)); }, "allowed"));
            net.Set("relay", DynValue.NewCallback((c, a) => { m.Budget.Charge(8); return NetRelayName(m); }, "relay"));
            net.Set("connect", DynValue.NewCallback((c, a) => { m.Budget.Charge(64); return NetConnect(m, a); }, "connect"));
            ffxu.Set("net", ReadOnly(m, net, "ffxu.net"));
        }

        /// <summary><c>ffxu.net.relay()</c>: <c>host[:port]</c> of the mod's link, or of the relay a connect would take now;
        /// else false and why.</summary>
        private DynValue NetRelayName(Mod m)
        {
            if (m.NetLink is { Over: false }) return DynValue.NewString(m.NetLinkRelay);
            string refused = NetRefusal(m);
            if (refused != null) return Answer(refused);
            var address = ((IModNet)_services).NetRelay(out refused);
            return address == null ? Answer(refused) : DynValue.NewString(address.Display);
        }

        private DynValue NetConnect(Mod m, CallbackArguments a)
        {
            string refused = NetRefusal(m);
            if (refused != null) return Answer(refused);
            var hello = NetHelloOf(a.AsType(0, "connect", DataType.Table).Table);
            refused = Net.NetHello.BadName(hello.Name);
            if (refused != null) return Answer(refused);
            if (m.NetLink is { Over: false }) return Answer("the mod has a link already");
            double now = _clock();
            if (now < m.NetNextConnect) return Answer("too soon after the last connect");
            var address = ((IModNet)_services).NetRelay(out refused);
            if (address == null) return Answer(refused);
            m.NetNextConnect = now + NetConnectEverySeconds;
            if (m.NetLink != null) NetEnd(m.NetLink);
            m.NetLink = null;
            var link = NetOpen(address, hello);
            DynValue table;
            try { table = NetTable(m, link); }
            catch { NetEnd(link); throw; } // never a link that no mod holds
            m.NetLink = link;
            m.NetLinkRelay = address.Display;
            return table;
        }

        private static Net.NetHello NetHelloOf(Table options)
        {
            var hello = new Net.NetHello();
            foreach (var pair in options.Pairs)
            {
                string key = pair.Key.Type == DataType.String ? pair.Key.String : "?";
                switch (key)
                {
                    case "name" when pair.Value.Type == DataType.String: hello.Name = pair.Value.String; break;
                    case "color": hello.Color = NetWhole(pair.Value, uint.MaxValue, "color must be a whole number 0..0xFFFFFFFF (RGBA)"); break;
                    case "features":
                        hello.Features = NetWhole(pair.Value, Net.NetHello.KnownFeatures, "features must be a sum of 1 (chat), 2 (boot) and 4 (handover)");
                        break;
                    case "name": throw new ScriptRuntimeException("ffxu.net.connect: name must be a string");
                    default: throw new ScriptRuntimeException("ffxu.net.connect: takes name, color and features (the relay is the player's choice), not '" + key + "'");
                }
            }
            return hello;
        }

        private static uint NetWhole(DynValue v, uint most, string what)
        {
            if (v.Type == DataType.Number && v.Number >= 0 && v.Number <= most && Math.Floor(v.Number) == v.Number) return (uint)v.Number;
            throw new ScriptRuntimeException("ffxu.net.connect: " + what);
        }

        // ---- the link's methods -------------------------------------------------------------------------------------

        private DynValue NetTable(Mod m, Net.NetLink link)
        {
            var t = new Table(m.Script);
            DynValue self = null, info = null;
            Net.NetInfo infoOf = null;
            string infoWhy = null;
            void Method(string name, int cost, Func<CallbackArguments, DynValue> run) =>
                t.Set(name, DynValue.NewCallback((c, a) =>
                {
                    m.Budget.Charge(cost);
                    if (a.Count == 0 || a[0].Type != DataType.Table || !ReferenceEquals(a[0].Table, self.Table))
                        throw new ScriptRuntimeException($"link:{name}: call it with a colon, link:{name}(...)");
                    return run(a);
                }, name));

            Method("send", 8, a => Answer(NetSend(m, link, a.AsType(1, "send", DataType.String).String)));
            Method("poll", 8, a =>
            {
                var most = a.AsType(1, "poll", DataType.Number, true);
                return NetPoll(m, link, most.IsNil() ? NetPollFrames : most.Number);
            });
            Method("state", 4, a =>
            {
                if (info == null || !ReferenceEquals(infoOf, link.Info) || !ReferenceEquals(infoWhy, link.Why))
                {
                    infoOf = link.Info;
                    infoWhy = link.Why;
                    info = NetInfoTable(m, infoOf, infoWhy);
                }
                return DynValue.NewTuple(DynValue.NewString(NetStateNames[(int)(link.Over ? Net.NetState.Closed : link.State)]), info);
            });
            Method("stats", 16, a =>
            {
                var s = link.Stats();
                var r = new Table(m.Script);
                if (s.Ping >= 0) { r.Set("ping", DynValue.NewNumber(s.Ping)); r.Set("jitter", DynValue.NewNumber(s.Jitter)); }
                r.Set("queued", DynValue.NewNumber(s.Queued));
                r.Set("queued_bytes", DynValue.NewNumber(s.QueuedBytes));
                r.Set("waiting", DynValue.NewNumber(s.Waiting));
                r.Set("resumes", DynValue.NewNumber(s.Resumes));
                r.Set("sent", DynValue.NewNumber(s.Sent));
                r.Set("received", DynValue.NewNumber(s.Received));
                return DynValue.NewTable(r);
            });
            Method("now", 4, a => link.ServerNow(out double ms) ? DynValue.NewNumber(ms) : DynValue.Nil);
            Method("close", 4, a => { link.Close("closed by the mod"); return DynValue.True; });
            self = ReadOnly(m, t, "link");
            return self;
        }

        private DynValue NetInfoTable(Mod m, Net.NetInfo i, string why)
        {
            var t = new Table(m.Script);
            t.Set("player_id", DynValue.NewNumber(i.PlayerId));
            t.Set("handle", DynValue.NewString(i.Handle));
            t.Set("motd", DynValue.NewString(i.Motd));
            t.Set("features", DynValue.NewNumber(i.Features));
            t.Set("boot", DynValue.NewString(i.Boot));
            t.Set("session", DynValue.NewNumber(i.Session));
            t.Set("resumed", DynValue.NewBoolean(i.Resumed));
            t.Set("why", DynValue.NewString(why));
            return ReadOnly(m, t, "link:state()");
        }

        private static string NetSend(Mod m, Net.NetLink link, string text)
        {
            // refused before the bytes are made: a loop over a refused send costs little
            string refused = link.Refusal(text.Length == 0 ? -1 : text[0], text.Length);
            if (refused != null) return refused;
            m.Budget.Charge(text.Length >> 4);
            byte[] body = Net.NetBytes.From(text);
            return body == null ? "bytes" : link.Send(body);
        }

        private static DynValue NetPoll(Mod m, Net.NetLink link, double most)
        {
            if (!(most >= 1)) throw new ScriptRuntimeException("link:poll: max must be 1 or more");
            int frames = (int)Math.Min(most, NetPollFrames), bytes = 0, n = 0;
            var list = new Table(m.Script);
            m.Budget.BeginHost(); // making the strings is the host's work
            try
            {
                while (n < frames && bytes < NetPollBytes && link.Take() is { } body)
                {
                    bytes += body.Length;
                    list.Set(++n, DynValue.NewString(Net.NetBytes.Text(body)));
                }
            }
            finally { m.Budget.EndHost(); }
            return DynValue.NewTable(list);
        }

        // ---- the runtime's side -------------------------------------------------------------------------------------

        /// <summary>
        /// Tells each mod of its link's changes (<c>net_state</c>, to the mod that owns the link only) and closes the
        /// links the player's switch no longer allows. Every frame, the paused ones too; it never waits for the network.
        /// </summary>
        public void PollNet()
        {
            bool allowed = _services is IModNet { NetworkModsAllowed: true };
            for (int i = 0; i < _mods.Count; i++)
            {
                var m = _mods[i];
                if (m.NetLink is not { } link) continue;
                if (!allowed) link.Close(NetOff, false);
                while (link.NextLog(out string line)) _services.Log(m.Id, "net: " + NetLine(line), false);
                while (ReferenceEquals(m.NetLink, link) && link.NextChange())
                {
                    if (link.Closing && link.State != Net.NetState.Closed) continue; // the mod closed it: only the end is news
                    string state = NetStateNames[(int)link.State];
                    _services.Log(m.Id, "net: " + state + ": " + NetLine(link.Why), false);
                    FireNetState(m, state, link.Why);
                }
            }
            for (int i = _netEnding.Count - 1; i >= 0; i--)
            {
                if (!allowed) _netEnding[i].Close(NetOff, false);
                if (_netEnding[i].WaitEnd(0)) _netEnding.RemoveAt(i);
            }
        }

        /// <summary>One line of a text that may be the relay's.</summary>
        private static string NetLine(string text)
        {
            var b = new System.Text.StringBuilder(text.Length);
            foreach (char c in text) b.Append(char.IsControl(c) || c == '\u2028' || c == '\u2029' ? ' ' : c);
            return Clip(b.ToString(), 200);
        }

        // not through Fire: a link's state is its own mod's business
        private void FireNetState(Mod m, string state, string why)
        {
            var list = m.Handlers[(int)ModEvent.NetState];
            if (!m.Running || list == null || list.Count == 0) return;
            PushState(m);
            m.Args2[0] = DynValue.NewString(state);
            m.Args2[1] = DynValue.NewString(why);
            int n = list.Count;
            bool emptied = false;
            for (int h = 0; h < n && m.Running; h++)
                if (list[h] is { } fn) Invoke(m, fn, m.Args2, EventBudgetMs, EventNames[(int)ModEvent.NetState]);
                else emptied = true;
            DropEmptied(m, list, emptied);
        }

        private void NetEnd(Net.NetLink link)
        {
            link.Close("the mod stopped");
            _netEnding.Add(link);
        }

        /// <summary>The mod stops: its link says Bye and goes, on its own thread.</summary>
        private void StopApi56(Mod m)
        {
            if (m.NetLink != null) NetEnd(m.NetLink);
            m.NetLink = null;
        }

        /// <summary>Only when the game quits: gives the links of stopped mods up to <paramref name="ms"/> in all for their
        /// Bye, so that the others in a room see a player who left and not one who may come back.</summary>
        public void WaitNetEnd(int ms)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var link in _netEnding) link.WaitEnd(Math.Max(0, ms - (int)clock.ElapsedMilliseconds));
            _netEnding.Clear();
        }
    }
}
