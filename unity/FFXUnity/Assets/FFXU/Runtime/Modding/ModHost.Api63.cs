// FFXU (lane B614, mp-encounters): mod API 63 — `ffxu.encounters`: whether random battles can come, and a mod's wish for
// none. Two keys open what changes the game: the mod asks (`shared_battle = true` in mod.toml, which needs `net = true`)
// and the player allows (Settings › Mods › "Allow network mods").
//
// The game's own switch is never written: the runtime says each frame what the running mods want, and the native side
// (native/ffx-unity-core/src/encounter_gate.rs) answers the game's roll with it. So nothing has to be put back when a mod
// goes, whatever way it goes: its wish is a field of the mod, and a stopped mod's is no longer said.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>What the game and the player say about random battles now (API 63).</summary>
    public struct ModEncounterSwitches
    {
        /// <summary>A game is running and was read.</summary>
        public bool Valid;
        /// <summary>The game's own switch; nobody wears No Encounters.</summary>
        public bool Game, Gear;
        /// <summary>The player's booster: 0 none, 1 normal, 2 frequent (which does not ask the gear).</summary>
        public int Mode;
    }

    /// <summary>What API 63 asks of the runtime. A services object without it steers nothing.</summary>
    public interface IModEncounters
    {
        /// <summary>The switches as they stand now.</summary>
        ModEncounterSwitches Encounters();
        /// <summary>What the running mods want until the next call: no random battles, or the game's own way.</summary>
        void WantEncounters(bool off);
    }

    public sealed partial class ModHost
    {
        public const string SharedNotAsked = "the mod's mod.toml does not say shared_battle = true";
        public const string EncountersMissing = "random battles cannot be steered here";
        private const string NoGame = "the game is not running";

        public sealed partial class Mod
        {
            /// <summary>API 63: the mod wants no random battles.</summary>
            internal bool EncountersOff;
        }

        /// <summary>
        /// Why <paramref name="m"/> may not change battles for players together now, or null: its mod.toml must ask
        /// (<c>shared_battle = true</c>, which needs <c>net = true</c>) and the player must allow network mods. It needs no
        /// relay: a link that is down must not keep a mod from letting go. The one gate of every such call (API 61 and 63).
        /// </summary>
        internal string SharedBattleRefusal(Mod m)
        {
            if (!m.Running || m.Script == null) return NetStopped;
            if (!m.Manifest.SharedBattle) return SharedNotAsked;
            if (_services is not IModNet net) return NetMissing;
            return net.NetworkModsAllowed ? null : NetOff;
        }

        /// <summary>Adds API 63 (<c>ffxu.encounters</c>) to an API 63+ mod's <c>ffxu</c>.</summary>
        private void Api63(Mod m, Table ffxu)
        {
            var t = new Table(m.Script);
            t.Set("enabled", DynValue.NewCallback((c, a) => { m.Budget.Charge(8); return EncountersEnabled(m); }, "enabled"));
            t.Set("set", DynValue.NewCallback((c, a) => { m.Budget.Charge(8); return EncountersSet(m, OnOff(a, "set")); }, "set"));
            ffxu.Set("encounters", ReadOnly(m, t, "ffxu.encounters"));
        }

        /// <summary>The call's true or false and nothing else: MoonSharp's own check makes a boolean of anything, and a
        /// forgotten argument would switch random battles off.</summary>
        private static bool OnOff(CallbackArguments a, string what) =>
            a.Count > 0 && a[0].Type == DataType.Boolean ? a[0].Boolean
                : throw new ScriptRuntimeException("ffxu.encounters." + what + ": takes true or false");

        /// <summary>true, or false and who says no, or nil and why nobody can tell.</summary>
        private DynValue EncountersEnabled(Mod m)
        {
            if (_services is not IModEncounters game) return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(EncountersMissing));
            var s = game.Encounters();
            if (!s.Valid) return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(NoGame));
            string no = !s.Game ? "game" : s.Mode == 0 ? "player" : s.Mode == 1 && !s.Gear ? "gear" : EncountersOffBy();
            return no == null ? DynValue.True : DynValue.NewTuple(DynValue.False, DynValue.NewString(no));
        }

        private DynValue EncountersSet(Mod m, bool on)
        {
            string refused = SharedBattleRefusal(m);
            if (refused == null && _services is not IModEncounters) refused = EncountersMissing;
            if (refused != null) return Answer(refused);
            if (m.EncountersOff == !on) return DynValue.True;
            m.EncountersOff = !on;
            SayEncounters();
            return DynValue.True;
        }

        /// <summary>The first mod that wants no random battles, or null.</summary>
        private string EncountersOffBy()
        {
            for (int i = 0; i < _mods.Count; i++) if (_mods[i].EncountersOff) return _mods[i].Id;
            return null;
        }

        private void SayEncounters() => (_services as IModEncounters)?.WantEncounters(EncountersOffBy() != null);

        /// <summary>
        /// Every frame, the paused ones too: says again what the mods want, since the native side lets go of a wish that
        /// nobody repeats. The player's switch going off ends every wish for good: the mods have to ask again.
        /// </summary>
        public void PollEncounters()
        {
            if (_services is not IModEncounters) return;
            if (_services is not IModNet { NetworkModsAllowed: true })
                for (int i = 0; i < _mods.Count; i++) _mods[i].EncountersOff = false;
            SayEncounters();
        }

        /// <summary>The mod stops, however: its wish goes with it, and the game is told at once.</summary>
        private void StopApi63(Mod m)
        {
            if (!m.EncountersOff) return;
            m.EncountersOff = false;
            SayEncounters();
        }
    }
}
