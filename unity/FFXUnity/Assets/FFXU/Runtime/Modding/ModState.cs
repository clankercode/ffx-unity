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

    /// <summary>One battler as <c>ffxu.state.battlers[i]</c> shows it (lanes B91 and B92).</summary>
    public struct ModBattler
    {
        /// <summary>The battle's index: 0..17 the party (aeons included), 20.. the enemies.</summary>
        public int Index, Hp, MaxHp, Mp, MaxMp, Ctb;
        public string Name;
        /// <summary>Lane B92: the letter that tells same-named foes apart ("A", "B", ...; "" for none).</summary>
        public string Letter;
        /// <summary>An enemy (index 20 and up).</summary>
        public bool Enemy;
        /// <summary>For an enemy: Sensor or Scan has shown its HP (else its HP and MP read nil).</summary>
        public bool Revealed;
        public bool Dead, Haste, Slow;
        /// <summary>Lane B92: the open command can aim at it (while picking a target; else alive and in the battle).</summary>
        public bool Targetable;
        /// <summary>Its turn now (its command window is open or its action plays).</summary>
        public bool Acting;
        /// <summary>Where its head is on the screen: 0..1 from the top left; false <see cref="OnScreen"/> when it is
        /// behind the camera or not drawn.</summary>
        public bool OnScreen;
        public float X, Y;

        public bool Same(in ModBattler o) =>
            Index == o.Index && Hp == o.Hp && MaxHp == o.MaxHp && Mp == o.Mp && MaxMp == o.MaxMp && Ctb == o.Ctb
            && string.Equals(Name, o.Name, System.StringComparison.Ordinal) && string.Equals(Letter, o.Letter, System.StringComparison.Ordinal)
            && Targetable == o.Targetable && Enemy == o.Enemy && Revealed == o.Revealed && Dead == o.Dead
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
        public string Level = "";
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

namespace FFXU.Modding
{
    /// <summary>
    /// How a battle ended, for <c>battle_end</c>: "won" when the results showed or every enemy seen fell, "lost" when
    /// the whole party fell, else "fled". Fed each listed battler of each update. An enemy falls when it is listed dead
    /// or at 0 HP, or when it leaves the list while the battle goes on (a monster that dies with a death pattern leaves
    /// the battlers before any update shows it at 0 HP); one listed standing again was raised (Life, a second phase).
    /// An update that lists nobody is the battle tearing down and changes nothing.
    /// </summary>
    public sealed class BattleOutcome
    {
        private bool _results, _partyDown, _partyUp;
        private ulong _seen, _fell, _listed;
        private int _count;

        /// <summary>One listed battler of this update (index 20 and up an enemy).</summary>
        public void Battler(int index, bool enemy, bool down)
        {
            _count++;
            if (!enemy) { _partyUp |= !down; return; }
            if ((uint)index >= 64) return;
            ulong bit = 1UL << index;
            _seen |= bit;
            _listed |= bit;
            if (down) _fell |= bit; else _fell &= ~bit;
        }

        /// <summary>The update is over (<paramref name="results"/>: the results screen is open).</summary>
        public void EndUpdate(bool results)
        {
            if (results) _results = true;
            if (_count > 0)
            {
                _partyDown = !_partyUp;
                _fell |= _seen & ~_listed; // gone from the list mid-battle
            }
            _count = 0;
            _partyUp = false;
            _listed = 0;
        }

        /// <summary>Why the last <see cref="Take"/> said what it said (for the log).</summary>
        public string Why { get; private set; } = "";

        private static int Bits(ulong v) { int n = 0; for (; v != 0; v &= v - 1) n++; return n; }

        /// <summary>The result, and a clean start for the next battle.</summary>
        public string Take()
        {
            bool enemiesDown = _seen != 0 && (_fell & _seen) == _seen;
            string result = _partyDown ? "lost" : _results || enemiesDown ? "won" : "fled";
            Why = $"{result}: {Bits(_seen)} enemies seen, {Bits(_fell & _seen)} fell, results {(_results ? "shown" : "not shown")}, party {(_partyDown ? "down" : "up")}";
            _results = _partyDown = _partyUp = false;
            _seen = _fell = _listed = 0;
            _count = 0;
            return result;
        }
    }
}
