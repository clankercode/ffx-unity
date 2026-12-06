// FFXU (lane B62, lua-mods): what ffxu.state shows, filled by the runtime from the game's snapshot.
using System.Collections.Generic;

namespace FFXU.Modding
{
    /// <summary>One party member as <c>ffxu.state.party[i]</c> shows it.</summary>
    public struct ModPartyMember
    {
        public int Index, Hp, MaxHp, Mp, MaxMp;
        public string Name;
    }

    /// <summary>One battle actor as <c>ffxu.state.battlers[i]</c> shows it (lane B92).</summary>
    public struct ModBattler
    {
        public int Index;
        public string Name, Letter;
        public bool Enemy, Dead, Targetable;
    }

    /// <summary>
    /// The game's state as mods see it (<c>ffxu.state</c>, docs/modding.md), filled by <see cref="ModRuntime"/> from
    /// the snapshot FFXU already decodes and copied into each mod's read-only tables only where a value changed.
    /// Plain data, so the tests fill it by hand.
    /// </summary>
    public sealed class ModState
    {
        public int Map = -1;
        public string MapName = "";
        public string Level = "";
        public long Update = -1;
        public double GameTime, Speed = 1;
        public bool Paused, Battle, Movie, Menu, Control;
        public readonly List<ModPartyMember> Party = new List<ModPartyMember>();
        public readonly List<ModBattler> Battlers = new List<ModBattler>();
        public bool HasLeader;
        public float LeaderX, LeaderY, LeaderZ;
    }
}
