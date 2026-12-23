// FFXU (lane B595, mp-net): mod API 56 — `ffxu.net`, one link to a multiplayer relay. Two keys open it: the mod asks
// (`net = true` in mod.toml) and the player allows (Settings › Mods › "Allow network mods", off by default). The mod
// never names an address: the relay is the player's (NetGate).
using System;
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
        public const string NetMissing = "the network is not available here";
        public const string NetOff = "network mods are off (Settings › Mods › Allow network mods)";

        /// <summary>Why <paramref name="m"/> may not use the network now, or null: its mod.toml must ask
        /// (<c>net = true</c>), the player must allow network mods, and the run must have a relay it may reach.</summary>
        internal string NetRefusal(Mod m)
        {
            if (!m.Manifest.Net) return NetNotAsked;
            if (_services is not IModNet net) return NetMissing;
            if (!net.NetworkModsAllowed) return NetOff;
            return net.NetRelay(out string why) == null ? why : null;
        }

        /// <summary>Adds API 56 (<c>ffxu.net</c>) to an API 56+ mod's <c>ffxu</c>.</summary>
        private void Api56(Mod m, Table ffxu)
        {
            var net = new Table(m.Script);
            net.Set("allowed", DynValue.NewCallback((c, a) => { m.Budget.Charge(4); return Answer(NetRefusal(m)); }, "allowed"));
            net.Set("connect", DynValue.NewCallback((c, a) => { m.Budget.Charge(16); return NetConnect(m, a); }, "connect"));
            ffxu.Set("net", ReadOnly(m, net, "ffxu.net"));
        }

        private DynValue NetConnect(Mod m, CallbackArguments a) => Answer(NetRefusal(m) ?? NetMissing);

        /// <summary>The mod stops: its link goes.</summary>
        private void StopApi56(Mod m) { }
    }
}
