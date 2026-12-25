// FFXU (lane B614, mp-encounters): mod API 63 — `ffxu.encounters`: whether random battles can come, a mod's wish for none,
// its wish to hold one for a moment before it starts (`encounter_roll` tells it), and a room's formations; and
// `ffxu.field.warp`. Two keys open what changes the game: the mod asks (`shared_battle = true` in mod.toml, which needs
// `net = true`) and the player allows (Settings › Mods › "Allow network mods").
//
// The game's own switch is never written: the runtime says each frame what the running mods want, and the native side
// (native/ffx-unity-core/src/encounter_gate.rs) answers the game's roll with it. So nothing has to be put back when a mod
// goes, whatever way it goes: its wish is a field of the mod, and a stopped mod's is no longer said. A held battle is the
// same: the native side starts it as soon as no hold is said, and after 8 s in any case.
using System;
using FFXU.Interop;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>What the game and the player say about random battles now (API 63).</summary>
    public struct ModEncounterSwitches
    {
        /// <summary>A game is running and was read.</summary>
        public bool Valid;
        /// <summary>The game's own switches, the field scripts' included; nobody wears No Encounters.</summary>
        public bool Game, Gear;
        /// <summary>The player's booster: 0 none, 1 normal, 2 frequent (which does not ask the gear).</summary>
        public int Mode;
        /// <summary>Battles held so far (another number, another battle), the held one's label (map &lt;&lt; 16 | formation,
        /// 0 unknown) and for how many seconds more at most; 0 when none is held.</summary>
        public uint Held, Label;
        public double Left;
    }

    /// <summary>What API 63 asks of the runtime. A services object without it steers nothing.</summary>
    public interface IModEncounters
    {
        /// <summary>The switches as they stand now.</summary>
        ModEncounterSwitches Encounters();
        /// <summary>What the running mods want until the next call: no random battles, and to hold those that come. A call
        /// without <paramref name="hold"/> lets the one held now start.</summary>
        void WantEncounters(bool off, bool hold);
        /// <summary>A room's random battles from the game's own tables, or null while they cannot be read:
        /// <paramref name="why"/> is the fault then, or null when there was none.</summary>
        FfxGame.EncounterZone EncounterZone(int room, out string why);
        /// <summary>Takes the player to a room, natively checked. Null when asked for, else why not.</summary>
        string FieldWarp(int room, int entrance);
    }

    public sealed partial class ModHost
    {
        public const string SharedNotAsked = "the mod's mod.toml does not say shared_battle = true";
        public const string NoSuchRoom = "there is no such room";
        public const string EncountersMissing = "the game cannot be steered here";
        private const string NoGame = "the game is not running";

        public sealed partial class Mod
        {
            /// <summary>API 63: the mod wants no random battles.</summary>
            internal bool EncountersOff;
            /// <summary>API 63: the mod holds the random battles that come. One mod at a time.</summary>
            internal bool EncountersHold;
        }

        /// <summary>
        /// Why <paramref name="m"/> may not change battles for players together now, or null: its mod.toml must ask
        /// (<c>shared_battle = true</c>, which needs <c>net = true</c>) and the player must allow network mods. It needs no
        /// relay: a link that is down must not keep a mod from letting go. The one gate of every such call (API 61, 63 and 64).
        /// </summary>
        internal string SharedBattleRefusal(Mod m)
        {
            if (!m.Running || m.Script == null) return NetStopped;
            if (!m.Manifest.SharedBattle) return SharedNotAsked;
            if (_services is not IModNet net) return NetMissing;
            return net.NetworkModsAllowed ? null : NetOff;
        }

        /// <summary>The last held battle the holding mod was told of (<see cref="ModEncounterSwitches.Held"/>).</summary>
        private uint _encountersTold;

        /// <summary>Adds API 63 (<c>ffxu.encounters</c>) to an API 63+ mod's <c>ffxu</c>.</summary>
        private void Api63(Mod m, Table ffxu)
        {
            var t = new Table(m.Script);
            t.Set("enabled", DynValue.NewCallback((c, a) => { m.Budget.Charge(8); return EncountersEnabled(m); }, "enabled"));
            t.Set("set", DynValue.NewCallback((c, a) => { m.Budget.Charge(8); return EncountersSet(m, OnOff(a, "set")); }, "set"));
            t.Set("hold", DynValue.NewCallback((c, a) => { m.Budget.Charge(8); return EncountersHold(m, OnOff(a, "hold")); }, "hold"));
            t.Set("zone", DynValue.NewCallback((c, a) => { m.Budget.Charge(ZoneSteps); return EncounterZone(m, a); }, "zone"));
            ffxu.Set("encounters", ReadOnly(m, t, "ffxu.encounters"));
        }

        /// <summary>The call's true or false and nothing else: MoonSharp's own check makes a boolean of anything, and a
        /// forgotten argument would switch random battles off.</summary>
        private static bool OnOff(CallbackArguments a, string what) =>
            a.Count > 0 && a[0].Type == DataType.Boolean ? a[0].Boolean
                : throw new ScriptRuntimeException("ffxu.encounters." + what + ": takes true or false");

        /// <summary>Adds API 63's call to the <c>ffxu.field</c> table before it is sealed.</summary>
        private void Api63Field(Mod m, Table field) =>
            field.Set("warp", DynValue.NewCallback((c, a) => { m.Budget.Charge(64); return FieldWarp(m, a); }, "warp"));

        /// <summary>
        /// <c>ffxu.field.warp(room, entrance)</c>: true when the game was asked for the room, or false and why not. What the
        /// player is in the middle of (<c>ffxu.state.scene</c>) is refused here, since FFXU's own menus, movies and loading
        /// screen are nothing the game knows; the room, the entrance and the game's state are checked natively
        /// (<c>ffxu_field_warp</c>), as they may be another player's word.
        /// </summary>
        private DynValue FieldWarp(Mod m, CallbackArguments a)
        {
            double room = WarpNumber(a, 0, null), entrance = WarpNumber(a, 1, 0);
            string refused = EncountersRefusal(m) ?? PlayerBusy();
            if (refused != null) return Answer(refused);
            if (!(room >= 0 && room < RoomCount) || Math.Floor(room) != room) return Answer(NoSuchRoom);
            if (!(entrance >= 0 && entrance <= byte.MaxValue) || Math.Floor(entrance) != entrance) return Answer("there is no such entrance");
            return Answer(((IModEncounters)_services).FieldWarp((int)room, (int)entrance));
        }

        private static double WarpNumber(CallbackArguments a, int at, double? missing) =>
            a.Count > at && a[at].Type == DataType.Number ? a[at].Number
                : missing is { } value && (a.Count <= at || a[at].IsNil()) ? value
                : throw new ScriptRuntimeException("ffxu.field.warp: takes a room number and an entrance number");

        /// <summary>What the player is in the middle of, or null when free to act (<c>field.warp</c>, <c>battle_sync.begin</c>).</summary>
        private string PlayerBusy()
        {
            int bits = _state.SceneBits;
            const string nobody = "there is no player character";
            if (bits < 0) return nobody;
            if ((bits & ModScene.Battle) != 0) return "in a battle";
            if ((bits & ModScene.Loading) != 0) return "a room is loading";
            if ((bits & ModScene.Menu) != 0) return "a menu is open";
            if ((bits & ModScene.Dialog) != 0) return "somebody is talking";
            if ((bits & ModScene.Cutscene) != 0) return "in a cutscene";
            if ((bits & ModScene.NoPlayer) != 0) return nobody; // last: a battle or a room load has no leader either
            return _state.Paused ? "the game is paused" : null;
        }

        /// <summary>true, or false and who says no, or nil and why nobody can tell.</summary>
        private DynValue EncountersEnabled(Mod m)
        {
            if (_services is not IModEncounters game) return Unknown(EncountersMissing);
            var s = game.Encounters();
            if (!s.Valid) return Unknown(NoGame);
            string no = !s.Game ? "game" : s.Mode == 0 ? "player" : s.Mode == 1 && !s.Gear ? "gear" : EncountersOffBy();
            return no == null ? DynValue.True : DynValue.NewTuple(DynValue.False, DynValue.NewString(no));
        }

        private string EncountersRefusal(Mod m) =>
            SharedBattleRefusal(m) ?? (_services is IModEncounters ? null : EncountersMissing);

        private DynValue EncountersSet(Mod m, bool on)
        {
            string refused = EncountersRefusal(m);
            if (refused != null) return Answer(refused);
            if (m.EncountersOff == !on) return DynValue.True;
            m.EncountersOff = !on;
            SayEncounters();
            return DynValue.True;
        }

        private DynValue EncountersHold(Mod m, bool on)
        {
            string refused = EncountersRefusal(m);
            if (refused != null) return Answer(refused);
            if (m.EncountersHold == on) return DynValue.True;
            if (on)
            {
                if (EncountersHolder() is { } other) return Answer(other.Id + " holds them");
                _encountersTold = ((IModEncounters)_services).Encounters().Held; // what was held before is not its news
            }
            m.EncountersHold = on;
            SayEncounters();
            return DynValue.True;
        }

        /// <summary>What <c>ffxu.encounters.zone()</c> charges: once, and for each formation it gives.</summary>
        public const int ZoneSteps = 64, ZoneFormationSteps = 16;
        /// <summary>The game's event table ends here (map_jump.rs <c>ROOM_COUNT</c>).</summary>
        private const int RoomCount = 402;

        /// <summary><c>zone([room])</c>: the random battles of a room (the player's without one), or nil and why.</summary>
        private DynValue EncounterZone(Mod m, CallbackArguments a)
        {
            double room = _state.Map;
            if (a.Count > 0 && !a[0].IsNil())
                room = a[0].Type == DataType.Number ? a[0].Number
                    : throw new ScriptRuntimeException("ffxu.encounters.zone: takes a room number");
            if (!(room >= 0 && room < RoomCount) || Math.Floor(room) != room) return Unknown(NoSuchRoom);
            if (_services is not IModEncounters game) return Unknown(EncountersMissing);
            // reading the game's tables and making Lua's of them is the host's work; what it charges counts only outside it
            FfxGame.EncounterZone zone;
            string why;
            m.Budget.BeginHost();
            try { zone = game.EncounterZone((int)room, out why); }
            finally { m.Budget.EndHost(); }
            if (zone == null) return Unknown(why ?? "the game's tables cannot be read now");
            int count = 0;
            foreach (var g in zone.groups) count += g.formations.Length;
            m.Budget.Charge((long)count * ZoneFormationSteps);
            m.Budget.BeginHost();
            try
            {
                var groups = new Table(m.Script);
                foreach (var g in zone.groups)
                {
                    var formations = new Table(m.Script);
                    foreach (var f in g.formations)
                    {
                        var one = new Table(m.Script);
                        one.Set("id", DynValue.NewNumber(f.id));
                        one.Set("weight", DynValue.NewNumber(f.weight));
                        one.Set("label", DynValue.NewNumber((uint)zone.map << 16 | (uint)f.id));
                        formations.Append(ReadOnly(m, one, "a formation"));
                    }
                    var group = new Table(m.Script);
                    group.Set("rate", DynValue.NewNumber(g.rate));
                    group.Set("level", DynValue.NewString(g.level));
                    group.Set("formations", ReadOnly(m, formations, "formations"));
                    groups.Append(ReadOnly(m, group, "a group"));
                }
                var t = new Table(m.Script);
                t.Set("room", DynValue.NewNumber(room));
                if (zone.map > 0) t.Set("map", DynValue.NewNumber(zone.map));
                t.Set("groups", ReadOnly(m, groups, "groups"));
                return ReadOnly(m, t, "a zone");
            }
            finally { m.Budget.EndHost(); }
        }

        private static DynValue Unknown(string why) => DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));

        /// <summary>The mod that holds random battles, or null.</summary>
        private Mod EncountersHolder()
        {
            for (int i = 0; i < _mods.Count; i++) if (_mods[i].EncountersHold) return _mods[i];
            return null;
        }

        /// <summary>The first mod that wants no random battles, or null.</summary>
        private string EncountersOffBy()
        {
            for (int i = 0; i < _mods.Count; i++) if (_mods[i].EncountersOff) return _mods[i].Id;
            return null;
        }

        private void SayEncounters() => (_services as IModEncounters)?.WantEncounters(EncountersOffBy() != null, EncountersHolder() != null);

        /// <summary>
        /// Every frame, the paused ones too: says again what the mods want, since the native side lets go of a wish that
        /// nobody repeats, and tells the holding mod of a battle that is held now (<c>encounter_roll</c>). The player's
        /// switch going off ends every wish for good: the mods have to ask again.
        /// </summary>
        public void PollEncounters()
        {
            if (_services is not IModEncounters game) return;
            if (_services is not IModNet { NetworkModsAllowed: true })
                for (int i = 0; i < _mods.Count; i++) _mods[i].EncountersOff = _mods[i].EncountersHold = false;
            SayEncounters();
            if (EncountersHolder() is not { } m) return;
            var s = game.Encounters();
            if (s.Held == _encountersTold || !(s.Left > 0)) return;
            _encountersTold = s.Held;
            FireEncounterRoll(m, s.Label, s.Left);
        }

        // not through Fire: only the mod that holds the battle can answer it
        private void FireEncounterRoll(Mod m, uint label, double left)
        {
            var list = m.Handlers[(int)ModEvent.EncounterRoll];
            if (!m.Running || list == null || list.Count == 0) return;
            PushState(m);
            m.Args2[0] = label != 0 ? DynValue.NewNumber(label) : DynValue.Nil;
            m.Args2[1] = DynValue.NewNumber(left);
            int n = list.Count;
            bool emptied = false;
            for (int h = 0; h < n && m.Running; h++)
                if (list[h] is { } fn) Invoke(m, fn, m.Args2, EventBudgetMs, EventNames[(int)ModEvent.EncounterRoll]);
                else emptied = true;
            DropEmptied(m, list, emptied);
        }

        /// <summary>The mod stops, however: its wishes go with it, and the game is told at once.</summary>
        private void StopApi63(Mod m)
        {
            if (!m.EncountersOff && !m.EncountersHold) return;
            m.EncountersOff = m.EncountersHold = false;
            SayEncounters();
        }
    }
}
