// FFXU (lane B62, lua-mods): what ffxu.state shows, filled by the runtime from the game's snapshot.
// Lane B91 (lua-api-2): the battle's active battlers, the turn, the room, the story, gil, play time and the look.
using System.Collections.Generic;

namespace FFXU.Modding
{
    /// <summary>One party member as <c>ffxu.state.party[i]</c> shows it.</summary>
    public struct ModPartyMember
    {
        public int Index, Hp, MaxHp, Mp, MaxMp;
        public string Name;
    }

    /// <summary>One battler as <c>ffxu.state.battlers[i]</c> shows it (API 2).</summary>
    public struct ModBattler
    {
        /// <summary>The battle's index: 0..17 the party (aeons included), 20.. the enemies.</summary>
        public int Index, Hp, MaxHp, Mp, MaxMp, Ctb;
        public string Name;
        /// <summary>An enemy (index 20 and up).</summary>
        public bool Enemy;
        /// <summary>For an enemy: Sensor or Scan has shown its HP (else its HP and MP read nil).</summary>
        public bool Revealed;
        public bool Dead, Haste, Slow;
        /// <summary>Its turn now (its command window is open or its action plays).</summary>
        public bool Acting;
        /// <summary>Where its head is on the screen: 0..1 from the top left; false <see cref="OnScreen"/> when it is
        /// behind the camera or not drawn.</summary>
        public bool OnScreen;
        public float X, Y;

        public bool Same(in ModBattler o) =>
            Index == o.Index && Hp == o.Hp && MaxHp == o.MaxHp && Mp == o.Mp && MaxMp == o.MaxMp && Ctb == o.Ctb
            && ReferenceEquals(Name, o.Name) && Enemy == o.Enemy && Revealed == o.Revealed && Dead == o.Dead
            && Haste == o.Haste && Slow == o.Slow && Acting == o.Acting && OnScreen == o.OnScreen && X == o.X && Y == o.Y;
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
        public long Update = -1;
        public double GameTime, Speed = 1;
        public bool Paused, Battle, Movie, Menu, Control;
        public readonly List<ModPartyMember> Party = new List<ModPartyMember>();
        public bool HasLeader;
        public float LeaderX, LeaderY, LeaderZ;

        // ---- API 2 (lane B91) ----
        /// <summary>The entrance the room was entered by, and the running event's name (e.g. "bs/bsil0300"; "" none).</summary>
        public int Entrance;
        public string RoomCode = "";
        /// <summary>The story progress (the game's scenario counter).</summary>
        public int Story;
        public long Gil;
        /// <summary>Play time in seconds, as the save screens count it.</summary>
        public long PlayTime;
        /// <summary>The Classic look (F7) rather than the Remastered one.</summary>
        public bool Classic;
        /// <summary>In a battle: the battlers taking part (the party's active ones, aeons included, then the enemies).</summary>
        public readonly List<ModBattler> Battlers = new List<ModBattler>();
        /// <summary>Whose turn it is (a battler index), or -1.</summary>
        public int Turn = -1;
    }
}
