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

    /// <summary>Lane B172 (API 6): what a character plays, as <c>.motion</c>, <c>.motion_frame</c>, <c>.motion_speed</c>
    /// and <c>.motion_done</c> show it on <c>ffxu.state.party[i]</c> and <c>ffxu.state.battlers[i]</c>.</summary>
    public struct ModMotion
    {
        /// <summary>A drawn character stands for it (else the fields read nil).</summary>
        public bool Has;
        public int Slot;
        /// <summary>The game's whole motion id: <c>character &lt;&lt; 16 | number</c>.</summary>
        public uint Motion;
        public float Frame, Speed;
        /// <summary>The game's blend into this motion is done (flags bit 0x10000).</summary>
        public bool Done;

        public bool Same(in ModMotion o) =>
            Has == o.Has && Slot == o.Slot && Motion == o.Motion && Frame == o.Frame && Speed == o.Speed && Done == o.Done;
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
        /// <summary>Lane B248: the head is in front of the camera, so <see cref="X"/> and <see cref="Y"/> say where it is even
        /// when it is off the screen (they may lie outside 0..1). False: behind the camera or not drawn, and they are 0.</summary>
        public bool InFront;
        /// <summary>Lane B272: lasting status bitmask from <see cref="FFXU.Runtime.UI.Battle.BattlerInfo.StatusMask"/>.</summary>
        public ulong StatusMask;
        /// <summary>True when <see cref="StatusMask"/> was populated by the battle view.</summary>
        public bool HasStatusMask;
        /// <summary>Lane B272: Overdrive gauge fill and max, and whether FFX's enemy gauge flag shows it.</summary>
        public int Limit, LimitMax;
        public bool LimitBar;
        /// <summary>Lane B270 (API 10): the Ronso Rage command id this enemy teaches via Lancet (0 when none or party).</summary>
        public int RonsoRage;

        public bool Same(in ModBattler o) =>
            Index == o.Index && Hp == o.Hp && MaxHp == o.MaxHp && Mp == o.Mp && MaxMp == o.MaxMp && Ctb == o.Ctb
            && string.Equals(Name, o.Name, System.StringComparison.Ordinal) && string.Equals(Letter, o.Letter, System.StringComparison.Ordinal)
            && Targetable == o.Targetable && Enemy == o.Enemy && Revealed == o.Revealed && Dead == o.Dead
            && Haste == o.Haste && Slow == o.Slow && Acting == o.Acting && OnScreen == o.OnScreen && X == o.X && Y == o.Y && InFront == o.InFront
            && StatusMask == o.StatusMask && HasStatusMask == o.HasStatusMask
            && Limit == o.Limit && LimitMax == o.LimitMax && LimitBar == o.LimitBar
            && RonsoRage == o.RonsoRage;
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

        // ---- API 6 (lane B172) ----
        /// <summary>Each <see cref="Party"/> member's and each <see cref="Battlers"/> entry's motion, by the same index.</summary>
        public readonly List<ModMotion> PartyMotion = new List<ModMotion>();
        public readonly List<ModMotion> BattlerMotion = new List<ModMotion>();

        // ---- API 9 (lane B248) ----
        /// <summary>
        /// The Thunder Plains' lightning dodges, as the game's own event scripts count them: every bolt, every bolt
        /// dodged, the longest run and the run in progress (<see cref="FFXU.Interop.FfxGame.Lightning"/>).
        /// <see cref="LightningKnown"/> is false where they are not read (outside the plains' rooms).
        /// </summary>
        public bool LightningKnown;
        public int LightningStrikes, LightningDodged, LightningBest, LightningStreak;

        // ---- API 10 (lane B270) ----
        /// <summary>
        /// Kimahri's party membership (active or reserve), active battle presence, and learnt Ronso Rage command ids
        /// (<see cref="FFXU.Interop.FfxGame.Ronso"/>).
        /// </summary>
        public bool KimahriJoined, KimahriInBattle;
        public readonly List<int> KimahriRages = new List<int>();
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
        private bool _results, _partyDown, _partySeen, _partyUp;
        private ulong _seen, _fell, _listed;
        private int _count;

        /// <summary>One listed battler of this update (index 20 and up an enemy).</summary>
        public void Battler(int index, bool enemy, bool down)
        {
            _count++;
            if (!enemy) { _partySeen = true; _partyUp |= !down; return; }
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
                if (_partySeen) _partyDown = !_partyUp;
                _fell |= _seen & ~_listed; // gone from the list mid-battle
            }
            _count = 0;
            _partySeen = _partyUp = false;
            _listed = 0;
        }

        /// <summary>Why the last <see cref="Take"/> said what it said (for the log).</summary>
        public string Why { get; private set; } = "";

        private static int Bits(ulong v) { int n = 0; for (; v != 0; v &= v - 1) n++; return n; }

        /// <summary>The result, and a clean start for the next battle.</summary>
        public string Take()
        {
            bool enemiesDown = _seen != 0 && (_fell & _seen) == _seen;
            string result = _results ? "won" : _partyDown ? "lost" : enemiesDown ? "won" : "fled";
            Why = $"{result}: {Bits(_seen)} enemies seen, {Bits(_fell & _seen)} fell, results {(_results ? "shown" : "not shown")}, party {(_partyDown ? "down" : "up")}";
            _results = _partyDown = _partySeen = _partyUp = false;
            _seen = _fell = _listed = 0;
            _count = 0;
            return result;
        }
    }

    /// <summary>Tracks open menus ("pc", "esc", "main") across frames, including when FFXU's PC menu pauses updates.</summary>
    public sealed class ModMenuTracker
    {
        private bool _pc, _esc, _main;

        public bool Any => _pc || _esc || _main;

        public void Reset() { _pc = _esc = _main = false; }

        public void Seed(bool pc, bool esc, bool main) { _pc = pc; _esc = esc; _main = main; }

        public void Update(bool pc, bool esc, bool main, ModHost host)
        {
            Step(ref _main, main, "main", host);
            Step(ref _esc, esc, "esc", host);
            Step(ref _pc, pc, "pc", host);
        }

        private static void Step(ref bool was, bool now, string name, ModHost host)
        {
            if (was == now) return;
            was = now;
            if (now) { host.Fire(ModEvent.MenuOpened, name); host.Fire(ModEvent.MenuOpen, name); }
            else host.Fire(ModEvent.MenuClose, name);
        }
    }

    /// <summary>Spots newly appeared battle damage numbers across snapshots, handling duplicate hits and high speeds.</summary>
    public sealed class ModDamageTracker
    {
        private struct Seen
        {
            public int Battler, Value, Word, Colour, Age;
            public bool Matched;
        }

        private readonly List<Seen> _prev = new List<Seen>(16);
        private readonly List<Seen> _next = new List<Seen>(16);
        private bool _seeded;

        public void Reset() { _prev.Clear(); _next.Clear(); _seeded = false; }

        public void BeginUpdate()
        {
            _next.Clear();
            for (int i = 0; i < _prev.Count; i++) { var s = _prev[i]; s.Matched = false; _prev[i] = s; }
        }

        /// <summary>Records one live number (Age &lt; Life); true if this number is new since the last snapshot.</summary>
        public bool Observe(int battler, int value, int word, int colour, int age, long deltaUpdates)
        {
            _next.Add(new Seen { Battler = battler, Value = value, Word = word, Colour = colour, Age = age });
            int best = -1;
            for (int i = 0; i < _prev.Count; i++)
            {
                var p = _prev[i];
                if (p.Matched || p.Battler != battler || p.Value != value || p.Word != word || p.Colour != colour || p.Age >= age) continue;
                if (best < 0 || p.Age > _prev[best].Age) best = i;
            }
            if (best >= 0) { var p = _prev[best]; p.Matched = true; _prev[best] = p; return false; }
            if (!_seeded) return false;
            long maxNewAge = deltaUpdates > 1 ? deltaUpdates + 1 : 2;
            return age <= maxNewAge;
        }

        public void EndUpdate()
        {
            _prev.Clear();
            _prev.AddRange(_next);
            _seeded = true;
        }
    }

    /// <summary>
    /// Lane B270 (API 10): detects newly learnt Ronso Rages during an active battle (<c>rage_learnt</c>) and changes
    /// to the enemy roster or Kimahri's joined flag (<c>enemies_changed</c>), with zero GC allocations per update.
    /// </summary>
    public sealed class RonsoTracker
    {
        private struct EnemySig
        {
            public int Index, RonsoRage;
            public bool Dead;
        }

        private readonly int[] _prevRages = new int[32];
        private readonly int[] _newRages = new int[32];
        private int _prevRageCount;
        private bool _seeded;
        private readonly EnemySig[] _prevEnemies = new EnemySig[11];
        private int _prevEnemyCount;
        private bool _prevJoined;

        public void Reset()
        {
            _seeded = false;
            _prevRageCount = 0;
            _prevEnemyCount = 0;
            _prevJoined = false;
        }

        /// <summary>
        /// Steps the tracker against <paramref name="state"/> and fires <see cref="ModEvent.RageLearnt"/> /
        /// <see cref="ModEvent.EnemiesChanged"/> on <paramref name="host"/> as needed.
        /// Returns the number of newly learnt rages fired.
        /// </summary>
        public int Update(ModState state, bool battleStarted, ModHost host, System.Action<int> onRageLearnt = null)
        {
            var rages = state.KimahriRages;
            int count = System.Math.Min(rages.Count, _prevRages.Length);
            int learnedCount = 0;
            if (_seeded && state.Battle && !battleStarted)
            {
                for (int i = 0; i < count; i++)
                {
                    int cmd = rages[i];
                    bool had = false;
                    for (int j = 0; j < _prevRageCount; j++)
                        if (_prevRages[j] == cmd) { had = true; break; }
                    if (!had && learnedCount < _newRages.Length) _newRages[learnedCount++] = cmd;
                }
            }
            for (int i = 0; i < count; i++) _prevRages[i] = rages[i];
            _prevRageCount = count;
            _seeded = true;
            for (int i = 0; i < learnedCount; i++)
            {
                onRageLearnt?.Invoke(_newRages[i]);
                host.Fire(ModEvent.RageLearnt, _newRages[i]);
            }

            if (!state.Battle)
            {
                _prevEnemyCount = 0;
                _prevJoined = state.KimahriJoined;
                return learnedCount;
            }
            int enemyCount = 0;
            bool changed = _prevJoined != state.KimahriJoined;
            var battlers = state.Battlers;
            for (int i = 0; i < battlers.Count; i++)
            {
                var b = battlers[i];
                if (!b.Enemy || enemyCount >= _prevEnemies.Length) continue;
                if (!changed && (enemyCount >= _prevEnemyCount
                    || _prevEnemies[enemyCount].Index != b.Index
                    || _prevEnemies[enemyCount].Dead != b.Dead
                    || _prevEnemies[enemyCount].RonsoRage != b.RonsoRage))
                    changed = true;
                _prevEnemies[enemyCount++] = new EnemySig { Index = b.Index, Dead = b.Dead, RonsoRage = b.RonsoRage };
            }
            if (enemyCount != _prevEnemyCount) changed = true;
            _prevEnemyCount = enemyCount;
            _prevJoined = state.KimahriJoined;
            if (changed) host.Fire(ModEvent.EnemiesChanged);
            return learnedCount;
        }
    }
}
