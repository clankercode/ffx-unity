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
        /// <summary>Lane B92: the open command can aim at it while picking a target; with no target pick open it is
        /// only "alive and in the battle" while the battle is already active (never during the opening), so it is
        /// not a general "can be aimed at" flag — the battle view's own flags carry that.</summary>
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
        /// <summary>Lane B291 (API 13): which arena fiend this enemy is (the arena list's row, 0-based), -1 when none or party.</summary>
        public int ArenaId;
        /// <summary>Lane B291 (API 13): how many times that fiend was captured (0..10; 0 when <see cref="ArenaId"/> is -1).</summary>
        public int Captures;
        /// <summary>Lane B320 (API 14): monster id (<c>0x1000 + mNNN</c>; 0 for party or unknown).</summary>
        public int MonsterId;
        /// <summary>Lane B320 (API 14): true when overkill flag (+0xf5f) or threshold counter spent is active.</summary>
        public bool Overkill;
        /// <summary>Lane B320 (API 14): true when the battle target cursor currently highlights this battler.</summary>
        public bool Targeted;
        /// <summary>Lane B320 (API 14): camera-space depth (for front-to-back plate sorting).</summary>
        public float Depth;
        /// <summary>Lane B328 (API 15): true when Scan has revealed this battler (<c>+0x616</c> bit 0 or Scan window).</summary>
        public bool Scanned;
        /// <summary>Lane B328 (API 15): monster overkill threshold (<c>+0x5a4</c>); 0 under <c>NO_OVERKILL</c>, non-positive, or party.</summary>
        public int OverkillThreshold;
        /// <summary>Lane B328 (API 15): live overkill damage still needed by the current action (<c>+0xf60</c> clamped &gt;= 0); 0 once spent, under <c>NO_OVERKILL</c>, or party.</summary>
        public int OverkillLeft;
        /// <summary>Lane B375 (API 20): Doom countdown (<c>+0x5c8</c>) and initial count (<c>+0x5c9</c>); active when Doom bit 39 is set.</summary>
        public int DoomCounter, DoomStart;
        /// <summary>Lane B375 (API 20): true when <see cref="DoomCounter"/> and status counters came from the native battle view.</summary>
        public bool HasStatusCounters;
        /// <summary>Lane B375 (API 20): the 13 status duration counters (<c>+0x608..+0x614</c>) packed inline (0..7 in Lo, 8..12 in Hi; zero heap alloc).</summary>
        public ulong StatusCountersLo, StatusCountersHi;
        /// <summary>Lane B432 (API 31): monster traits (flying +0x505, armored +0x5b8 bit 0, stealable spoils, chest m211) and affinities (+0x5da..+0x5dd).</summary>
        public bool Flying, Armored, Stealable, Chest;
        public byte Evasion, StealCount, StealChance, ElemWeak, ElemAbsorb, ElemImmune, ElemHalf;

        public byte StatusCounter(int slot)
        {
            if ((uint)slot >= 13u) return 0;
            return slot < 8
                ? (byte)((StatusCountersLo >> (slot * 8)) & 0xffUL)
                : (byte)((StatusCountersHi >> ((slot - 8) * 8)) & 0xffUL);
        }

        public void SetStatusCounter(int slot, byte value)
        {
            if ((uint)slot >= 13u) return;
            if (slot < 8)
            {
                int shift = slot * 8;
                StatusCountersLo = (StatusCountersLo & ~(0xffUL << shift)) | ((ulong)value << shift);
            }
            else
            {
                int shift = (slot - 8) * 8;
                StatusCountersHi = (StatusCountersHi & ~(0xffUL << shift)) | ((ulong)value << shift);
            }
        }

        public bool Same(in ModBattler o) =>
            Index == o.Index && Hp == o.Hp && MaxHp == o.MaxHp && Mp == o.Mp && MaxMp == o.MaxMp && Ctb == o.Ctb
            && string.Equals(Name, o.Name, System.StringComparison.Ordinal) && string.Equals(Letter, o.Letter, System.StringComparison.Ordinal)
            && Targetable == o.Targetable && Enemy == o.Enemy && Revealed == o.Revealed && Scanned == o.Scanned && Dead == o.Dead
            && Haste == o.Haste && Slow == o.Slow && Acting == o.Acting && OnScreen == o.OnScreen && X == o.X && Y == o.Y && InFront == o.InFront
            && StatusMask == o.StatusMask && HasStatusMask == o.HasStatusMask
            && Limit == o.Limit && LimitMax == o.LimitMax && LimitBar == o.LimitBar
            && RonsoRage == o.RonsoRage && ArenaId == o.ArenaId && Captures == o.Captures
            && MonsterId == o.MonsterId && Overkill == o.Overkill && OverkillThreshold == o.OverkillThreshold && OverkillLeft == o.OverkillLeft
            && Targeted == o.Targeted && Depth == o.Depth
            && DoomCounter == o.DoomCounter && DoomStart == o.DoomStart && HasStatusCounters == o.HasStatusCounters
            && StatusCountersLo == o.StatusCountersLo && StatusCountersHi == o.StatusCountersHi
            && Flying == o.Flying && Armored == o.Armored && Stealable == o.Stealable && Chest == o.Chest
            && Evasion == o.Evasion && StealCount == o.StealCount && StealChance == o.StealChance
            && ElemWeak == o.ElemWeak && ElemAbsorb == o.ElemAbsorb && ElemImmune == o.ElemImmune && ElemHalf == o.ElemHalf;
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
        /// <summary>Lane B609 (API 65): the game's index of the place <see cref="MapName"/> names (1..1023); 0 none. Both
        /// are written by <see cref="ModPlace.Read"/>.</summary>
        public int Place;
        public string Level = "";
        public long Update = -1;
        public double GameTime, Speed = 1;
        public bool Paused, Battle, Movie, Menu, Control;
        /// <summary>Lane B524 review: a scripted scene is on screen (the snapshot has messages): talk, a chest
        /// dialogue or a cutscene beat. The field loop ends on it at once; it is not a lost-control flicker.</summary>
        public bool Scripted;
        /// <summary>Lane B553: the battle results page is up (the game's own results screen, whose pages are
        /// message windows — so <see cref="Scripted"/> is on with it). A battle's tail, not a cutscene: the
        /// field loop pauses through it like a battle and resumes after, whatever the results-skip setting.</summary>
        public bool Results;
        public readonly List<ModPartyMember> Party = new List<ModPartyMember>();
        public bool HasLeader;
        public float LeaderX, LeaderY, LeaderZ;

        // ---- API 59 (lane B599, mp-field-read) ----
        /// <summary>The leader's facing, radians in (-pi, pi]: the game's own angle, (cos, sin) along its (x, z).</summary>
        public float LeaderYaw;
        /// <summary>Units per second over the ground (<see cref="ModGroundSpeed"/>), and the game's own motion speed as a
        /// Pose's gait (-1 unknown).</summary>
        public float LeaderSpeed, LeaderGait = -1;
        /// <summary>The motion playing (<c>character &lt;&lt; 16 | number</c>).</summary>
        public uint LeaderMotion;
        /// <summary>The model's name ("c001") and the multiplayer mods' number for it (0 none).</summary>
        public string LeaderModel = "";
        public int LeaderKey;
        /// <summary>Whose speed <see cref="LeaderSpeed"/> is: the character's slot and the room.</summary>
        public int LeaderSlot = -1, LeaderRoom = -1;
        /// <summary>What the player is in the middle of (<see cref="ModScene"/>'s bits; 0 free to act), or -1 before the
        /// game was read.</summary>
        public int SceneBits = -1;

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

        // ---- API 46 (lane B516) ----
        /// <summary>
        /// The Magic Urn battles' shared pick and outcome, as the game's own battle scripts read them
        /// (<see cref="FFXU.Interop.FfxGame.MagicUrn"/>): <see cref="MagicUrnKnown"/> is true only in the urn formations
        /// nagi05_06 and nagi05_50. <see cref="MagicUrnPick"/> is the trap index (0..4; trap slot = 20 + pick);
        /// <see cref="MagicUrnOutcome"/> is 100 at rest, 0..7 a Bingo! prize, 8 Wrong!.
        /// <see cref="MagicUrnHitMask"/> bits 0..4: urn slot 20+k already hit (a second hit is always Wrong!).
        /// </summary>
        public bool MagicUrnKnown;
        public uint MagicUrnScene;
        public int MagicUrnPick, MagicUrnOutcome;
        public uint MagicUrnHitMask;

        // ---- API 10 (lane B270) ----
        /// <summary>
        /// Kimahri's party membership (active or reserve), active battle presence, and learnt Ronso Rage command ids
        /// (<see cref="FFXU.Interop.FfxGame.Ronso"/>).
        /// </summary>
        public bool KimahriJoined, KimahriInBattle;
        public readonly List<int> KimahriRages = new List<int>();

        // ---- API 13 (lane B291) ----
        /// <summary>
        /// The monster arena as the game counts it (<see cref="FFXU.Interop.FfxGame.Capture"/>): <see cref="ArenaKnown"/>
        /// once the list was read; per arena fiend (the list's row, 0-based) its capture count (0..10), the Area
        /// Conquest area it lives in (2..14; 100..102 the arena's own) and its species group.
        /// </summary>
        public bool ArenaKnown;
        public readonly int[] ArenaCaptures = new int[FFXU.Interop.FfxGame.CaptureRows];
        public readonly int[] ArenaAreas = new int[FFXU.Interop.FfxGame.CaptureRows];
        public readonly int[] ArenaSpecies = new int[FFXU.Interop.FfxGame.CaptureRows];
        /// <summary>A capture count or the list changed since the last update (set by the runtime, read by the host).</summary>
        public int ArenaVersion;

        // ---- API 41 (lane B473) ----
        /// <summary>
        /// The arena list's own monster per row (the kernel's number, <c>mNNN</c>; 0 where the list has none), by the
        /// list's row: read from the running game once a save is loaded, so it does not change with the counts.
        /// <see cref="ArenaMonstersVersion"/> moves when it was read.
        /// </summary>
        public bool ArenaMonstersKnown;
        public readonly int[] ArenaMonsters = new int[FFXU.Interop.FfxGame.CaptureRows];
        public int ArenaMonstersVersion;
        /// <summary>
        /// API 50 (lane B506): every arena list row's fiend name in the running language, by the list's row ("" while
        /// that row has no monster or the names are not read yet). <see cref="ArenaNamesVersion"/> moves when the
        /// names changed (once the list is read, and on a language change).
        /// </summary>
        public readonly string[] ArenaNames = new string[FFXU.Interop.FfxGame.CaptureRows];
        public int ArenaNamesVersion;
        /// <summary>The highest Area Conquest area id the game gives (2..14; the arena's own groups start at 100).</summary>
        public const int ArenaAreaMax = 14;
        /// <summary>
        /// API 50 (lane B506): the keeper screens' own names for the Area Conquest areas, by area id (2..14; ""
        /// until the names are read). The names come from the game's help project joined with the arena list's own
        /// areas: ten areas through the keeper's own fiend-list screens, the other three (the game's ids 11, 13 and
        /// 14, whose grid cells open no screen) through the game's own room census (lane B537).
        /// <see cref="ArenaAreaNamesVersion"/> moves when a name changed.
        /// </summary>
        public readonly string[] ArenaAreaNames = new string[ArenaAreaMax + 1];
        public int ArenaAreaNamesVersion;
        /// <summary>
        /// The arena fiends of the region the room lies in: <see cref="ArenaRegionRows"/> holds their rows (the arena
        /// list's, 0-based) in the list's order with a name each, and <see cref="ArenaRegionArea"/> the Area Conquest
        /// area (2..14; 0 outside regions with arena fiends). <see cref="ArenaRegionKnown"/> once the room's
        /// encounters and the arena list were both read; <see cref="ArenaRegionVersion"/> moves when any of it changes.
        /// </summary>
        public bool ArenaRegionKnown;
        public int ArenaRegionArea, ArenaRegionVersion;
        /// <summary>The map number the game's encounter lookup rolls by in this room (the later map in g_SaveData;
        /// review B506 over lane B535), once read; 0 while it was not read yet (not in the field, or no mod asks for
        /// API 41). Never the event map, which keys fields the game does not roll in this room.</summary>
        public int ArenaJumpMap;
        public readonly List<int> ArenaRegionRows = new List<int>();
        public readonly List<string> ArenaRegionNames = new List<string>();
        /// <summary>One of the first three party members (battle party in battle, front line outside it) has a Capture weapon.</summary>
        public bool CaptureReady;
        /// <summary>Each of those three: its character index (-1 empty) and whether its weapon has Capture.</summary>
        public readonly int[] CaptureMembers = { -1, -1, -1 };
        public readonly bool[] CaptureWeapons = new bool[FFXU.Interop.FfxGame.CaptureMembers];

        // ---- API 14 (lane B320) ----
        /// <summary>Battle scene id (<c>field &lt;&lt; 16 | formation</c>, 0 outside battle).</summary>
        public uint BattleScene;
        /// <summary>Currently executing action's actor index (-1 none) and command id (-1 none).</summary>
        public int ActingActor = -1, ActingCommand = -1;
        /// <summary>Whether the battle command menu or help/status band is open.</summary>
        public bool BattleMenu, BattleHelp;

        // ---- API 15 (lane B328) ----
        /// <summary>Whether party Sensor is active in battle (<see cref="FFXU.Runtime.UI.Battle.SensorState.PartySensor"/>; false outside battle).</summary>
        public bool Sensor;
        /// <summary>Whether the battle forbids overkills (<see cref="FFXU.Runtime.UI.Battle.SensorState.NoOverkill"/>; false outside battle).</summary>
        public bool NoOverkill;

        // ---- API 17 (lane B355) ----
        /// <summary>True while FFXU's airship password screen (<c>NameEntryView</c> with <c>target &lt; 0</c>) is open.</summary>
        public bool PasswordEntry;

        // ---- API 18 (lane B365) ----
        /// <summary>True while the compilation sphere's own screens are up (the game's save machine in its merge states, 0x15..0x1b).</summary>
        public bool CompilationSphere;

        // ---- API 28 (lane B421) ----
        /// <summary>True while Rikku's Mix item-pick battle list (window kind 0x14) is open.</summary>
        public bool MixMenu;

        // ---- API 31 (lane B432) ----
        /// <summary>True while F4 auto-battle (<c>s.Boosters.AutoBattle</c>) is active.</summary>
        public bool AutoBattle;

        /// <summary>
        /// Lane B291: an area's Area Conquest progress, the game's own rule (<c>CheckCaptMonster(area, 1)</c>): the area's
        /// arena fiends captured at least once, and how many the area has.
        /// </summary>
        public (int Done, int Total) AreaProgress(int area)
        {
            int done = 0, total = 0;
            if (!ArenaKnown || area < 1) return (0, 0); // rows past the list read area 0
            for (int i = 0; i < ArenaAreas.Length; i++)
            {
                if (ArenaAreas[i] != area) continue;
                total++;
                if (ArenaCaptures[i] >= 1) done++;
            }
            return (done, total);
        }

        /// <summary>
        /// Lane B537: an area by the completion rule (a region is done only when every fiend is at the arena's
        /// max): the area's arena fiends at <see cref="FFXU.Interop.FfxGame.CaptureMax"/>, how many fiends the area
        /// has, and how many of them were never captured (the unknown ones, which are not done). The arena's own
        /// creations (rows from <see cref="FFXU.Runtime.UI.Arena.ArenaCapturesState.CapturableLen"/>) count by their beaten flag and are
        /// never unknown. The game's own Area Conquest test stays <see cref="AreaProgress"/>.
        /// </summary>
        public (int Done, int Total, int Unknown) AreaCompletion(int area)
        {
            int done = 0, total = 0, unknown = 0;
            if (!ArenaKnown || area < 1) return (0, 0, 0); // rows past the list read area 0
            for (int i = 0; i < ArenaAreas.Length; i++)
            {
                if (ArenaAreas[i] != area) continue;
                int n = ArenaCaptures[i];
                total++;
                if (i >= FFXU.Runtime.UI.Arena.ArenaCapturesState.CapturableLen) { if (n >= 1) done++; continue; }
                if (n >= FFXU.Interop.FfxGame.CaptureMax) done++;
                else if (n <= 0) unknown++;
            }
            return (done, total, unknown);
        }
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

        public void Reset() { _prev.Clear(); _next.Clear(); _seeded = false; _battleUpdates = -1; }

        /// <summary>
        /// Lane B472: how many game updates a battle's start announces nothing for (one second of the game's: no blow
        /// lands while a battle begins).
        /// </summary>
        public const int BattleStartGraceUpdates = 30;

        private long _battleUpdates = -1;

        /// <summary>
        /// Lane B472: a battle began. A number the game still lists in this battle's first updates may be one alive
        /// when the last battle's updates stopped: a battle begun from the field empties the list
        /// (<c>MsNumberGetMem</c>, after <c>MsBattleFree</c>; <c>MsNumberInit</c> itself runs once, at the game's
        /// start), an event battle is begun without either, and no live run has carried one. The battle's first
        /// updates announce nothing and only remember, so such a number is never a blow of this battle.
        /// </summary>
        public void BattleStarted() { _battleUpdates = 0; }

        /// <summary>
        /// Lane B472: the battle's first updates (see <see cref="BattleStarted"/>), counted as the game's are.
        /// </summary>
        public bool InGrace => _battleUpdates >= 0 && _battleUpdates < BattleStartGraceUpdates;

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
            if (!_seeded || InGrace) return false;
            long maxNewAge = deltaUpdates > 1 ? deltaUpdates + 1 : 2;
            return age <= maxNewAge;
        }

        /// <summary>
        /// The update is over. Out of battle (<paramref name="inBattle"/> false) the last in-battle set stays as the
        /// past (lane B472): a number the game still lists when the next battle begins is known, not new.
        /// <paramref name="updates"/> is how many game updates this read holds (one at most speeds, more folded into a
        /// frame at x8 or on a long frame): the battle's start grace is counted in them, as the game ages its numbers,
        /// not in reads (its review: counted in reads, the grace was four times as long at x8).
        /// </summary>
        public void EndUpdate(bool inBattle = true, long updates = 1)
        {
            if (!inBattle) return;
            _prev.Clear();
            _prev.AddRange(_next);
            _seeded = true;
            if (_battleUpdates >= 0) _battleUpdates += updates > 1 ? updates : 1;
        }
    }

    /// <summary>
    /// Lane B472: who holds each enemy slot (20 up). A slot that now lists another monster, or one that stands again
    /// after it fell or left, is a new target: what was drawn for the old one must go.
    /// </summary>
    public sealed class SlotHolders
    {
        public const int First = 20, Count = 20;

        private readonly int[] _id = new int[Count];
        private readonly bool[] _dead = new bool[Count], _listed = new bool[Count];

        public void Reset()
        {
            for (int i = 0; i < Count; i++) { _id[i] = 0; _dead[i] = false; _listed[i] = false; }
        }

        public void BeginUpdate()
        {
            for (int i = 0; i < Count; i++) _listed[i] = false;
        }

        /// <summary>One listed battler of this update; true when another monster (or a raised one) took its slot.</summary>
        public bool Note(int battler, int monsterId, bool dead)
        {
            int i = battler - First;
            if (monsterId <= 0 || i < 0 || i >= Count) return false;
            bool replaced = !dead && _id[i] > 0 && (_id[i] != monsterId || _dead[i]);
            _id[i] = monsterId;
            _dead[i] = dead;
            _listed[i] = true;
            return replaced;
        }

        /// <summary>A holder the update did not list is gone: its kind coming back is a new target.</summary>
        public void EndUpdate()
        {
            for (int i = 0; i < Count; i++) if (!_listed[i]) _dead[i] = true;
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
            public int Index, RonsoRage, ArenaId, Captures;
            public bool Dead;
            public string Name;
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
                    || _prevEnemies[enemyCount].RonsoRage != b.RonsoRage
                    || _prevEnemies[enemyCount].ArenaId != b.ArenaId
                    || _prevEnemies[enemyCount].Captures != b.Captures
                    || !string.Equals(_prevEnemies[enemyCount].Name, b.Name, System.StringComparison.Ordinal)))
                    changed = true;
                _prevEnemies[enemyCount++] = new EnemySig
                {
                    Index = b.Index, Dead = b.Dead, RonsoRage = b.RonsoRage, ArenaId = b.ArenaId, Captures = b.Captures,
                    Name = b.Name,
                };
            }
            if (enemyCount != _prevEnemyCount) changed = true;
            _prevEnemyCount = enemyCount;
            _prevJoined = state.KimahriJoined;
            if (changed) host.Fire(ModEvent.EnemiesChanged);
            return learnedCount;
        }
    }

    /// <summary>
    /// Lane B291 (API 13): copies <see cref="FFXU.Interop.FfxGame.Capture"/>'s buffers into <see cref="ModState"/> and
    /// tells when a capture count, the list, the first three or their Capture weapons changed (no allocation).
    /// </summary>
    public sealed class CaptureTracker
    {
        private int _seenVersion = -1;
        private bool _seenReady, _seeded;
        private readonly int[] _seenMembers = new int[FFXU.Interop.FfxGame.CaptureMembers];
        private readonly bool[] _seenWeapons = new bool[FFXU.Interop.FfxGame.CaptureMembers];

        /// <summary>Copies one read into <paramref name="state"/>; bumps <see cref="ModState.ArenaVersion"/> when a count,
        /// an area or a species differs.</summary>
        public void Read(ModState state, in FFXU.Interop.FfxGame.CaptureRecord record, FFXU.Interop.FfxGame.CaptureBuffers b)
        {
            int rows = System.Math.Min((int)record.Rows, state.ArenaCaptures.Length);
            bool changed = !state.ArenaKnown;
            for (int i = 0; i < state.ArenaCaptures.Length; i++)
            {
                int c = i < rows ? b.Captures[i] : 0, a = i < rows ? b.Areas[i] : 0, sp = i < rows ? b.Species[i] : 0;
                if (state.ArenaCaptures[i] == c && state.ArenaAreas[i] == a && state.ArenaSpecies[i] == sp) continue;
                state.ArenaCaptures[i] = c; state.ArenaAreas[i] = a; state.ArenaSpecies[i] = sp;
                changed = true;
            }
            state.ArenaKnown = true;
            if (changed) state.ArenaVersion++;
            state.CaptureReady = record.CaptureReady != 0;
            for (int i = 0; i < state.CaptureMembers.Length; i++)
            {
                int chr = b.Party[i];
                state.CaptureMembers[i] = chr == 0xff ? -1 : chr;
                state.CaptureWeapons[i] = chr != 0xff && b.PartyCapture[i] != 0;
            }
        }

        /// <summary>Nothing known (no game, or no mod asks for API 13).</summary>
        public void Clear(ModState state)
        {
            if (!state.ArenaKnown && !state.CaptureReady) return;
            state.ArenaKnown = false;
            System.Array.Clear(state.ArenaCaptures, 0, state.ArenaCaptures.Length);
            System.Array.Clear(state.ArenaAreas, 0, state.ArenaAreas.Length);
            System.Array.Clear(state.ArenaSpecies, 0, state.ArenaSpecies.Length);
            state.ArenaVersion++;
            state.CaptureReady = false;
            for (int i = 0; i < state.CaptureMembers.Length; i++) { state.CaptureMembers[i] = -1; state.CaptureWeapons[i] = false; }
        }

        public void Reset() { _seeded = false; _seenVersion = -1; }

        /// <summary>True once per change of the arena (<see cref="ModState.ArenaVersion"/>), of
        /// <see cref="ModState.CaptureReady"/>, or of the first three and their weapons; false on the first call.</summary>
        public bool Changed(ModState state)
        {
            bool changed = state.ArenaVersion != _seenVersion || state.CaptureReady != _seenReady;
            for (int i = 0; i < _seenMembers.Length; i++)
            {
                if (_seenMembers[i] != state.CaptureMembers[i] || _seenWeapons[i] != state.CaptureWeapons[i]) changed = true;
                _seenMembers[i] = state.CaptureMembers[i];
                _seenWeapons[i] = state.CaptureWeapons[i];
            }
            _seenVersion = state.ArenaVersion;
            _seenReady = state.CaptureReady;
            bool fire = changed && _seeded;
            _seeded = true;
            return fire;
        }
    }
}
