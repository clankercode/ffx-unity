#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>A long list shown a few rows at a time: the window scrolls only when the cursor leaves it.</summary>
    public static class ListWindow
    {
        /// <summary>The first row to show of <paramref name="count"/>, <paramref name="rows"/> at a time, from the last <paramref name="top"/>.</summary>
        public static int Top(int top, int cursor, int count, int rows)
        {
            if (cursor >= 0)
            {
                if (cursor < top) top = cursor;
                else if (cursor >= top + rows) top = cursor - rows + 1;
            }
            return Math.Clamp(top, 0, Math.Max(0, count - rows));
        }
    }

    /// <summary>A battle actor taking part, from the native battle view.</summary>
    public sealed class BattlerInfo
    {
        public const int FirstMonster = 20, NameBytes = 40, StatusCounterCount = 13;
        public int Index, Flags, IconType, IconNumber, Id, Slot = -1, Ctb, Tick, ExtraFlags;
        /// <summary>Lane B320: monster overkill flag (+0xf5f != 0).</summary>
        public bool OverkillFlag => (ExtraFlags & 1) != 0;
        /// <summary>Lane B320: monster overkill threshold counter spent (+0x5a4 &gt; 0 &amp;&amp; +0xf60 &lt;= 0 &amp;&amp; !NO_OVERKILL).</summary>
        public bool OverkillSpent => (ExtraFlags & 2) != 0;
        /// <summary>Lane B320: either the game's overkill flag or its spent threshold counter.</summary>
        public bool Overkill => (ExtraFlags & 3) != 0;
        /// <summary>Lane B328: monster is hidden from Sensor (<c>MsMenuCheckChrLook == 0</c>: <c>+0x5b8</c> bit 3 and <c>MENU_LOOK == 0</c>).</summary>
        public bool SensorHidden => (ExtraFlags & 4) != 0;
        /// <summary>Lane B328: Scan has been cast on this battler (<c>+0x616</c> bit 0, <see cref="BattleStatuses.BitScan"/>).</summary>
        public bool Scanned => HasStatusMask && (StatusMask & (1UL << BattleStatuses.BitScan)) != 0;
        /// <summary>Lane B328: monster overkill threshold (<c>+0x5a4</c>), 0 under <c>NO_OVERKILL</c>, when non-positive, or for party.</summary>
        public int OverkillThreshold;
        /// <summary>Lane B328: live overkill damage still needed by the current action (<c>+0xf60</c> clamped to &gt;= 0), 0 once spent, under <c>NO_OVERKILL</c>, or for party.</summary>
        public int OverkillLeft;
        /// <summary>Lane B328: true when this record came from a native view carrying overkill numbers (<c>size &gt;= 88</c>).</summary>
        public bool HasOverkillValues;
        /// <summary>Lane B375: Doom countdown (<c>+0x5c8</c>) and initial value (<c>+0x5c9</c>); active when <see cref="HasDoom"/> is true.</summary>
        public int DoomCounter, DoomCounterInit;
        /// <summary>Lane B375: the 13 status duration counters (<c>+0x608..+0x614</c>: Sleep..Slow; 0 off, 1..253 finite, 254/255 forever).</summary>
        public readonly byte[] StatusCounters = new byte[StatusCounterCount];
        /// <summary>Lane B375: true when this record came from a native view carrying Doom and status counters (<c>size &gt;= 104</c>).</summary>
        public bool HasStatusCounters;
        /// <summary>Lane B375: true when Doom (<see cref="BattleStatuses.BitDoom"/>) is active on this battler.</summary>
        public bool HasDoom => HasStatusMask && (StatusMask & (1UL << BattleStatuses.BitDoom)) != 0;
        public readonly byte[] Name = new byte[NameBytes];
        public int NameLength;
        /// <summary>The Overdrive gauge and its full mark (lane B21; 0 and 0 for a monster or an older view).</summary>
        public int Limit, LimitMax;
        /// <summary>
        /// <c>MsCheckLeftWindow</c>: 1 a Trigger Command on offer, 2 an Overdrive it can pay (Left opens them); 4 (lane
        /// B28) its right page lists a command (Right opens it).
        /// </summary>
        public int Left;
        public bool LimitFull => LimitMax > 0 && Limit >= LimitMax;
        /// <summary>
        /// Lane B28: where the game puts its head (its model's point 1, as <c>MsGetChrHeadPos</c> reads it) and the
        /// height of its feet, in field space (y down), this update. <see cref="HasHead"/> false: no model, no point
        /// 1, or an older library.
        /// </summary>
        public bool HasHead;
        public float HeadX, HeadY, HeadZ, Feet;
        public bool TriggerReady => (Left & 1) != 0;
        public bool OverdriveReady => (Left & 2) != 0;
        public bool RightPage => (Left & 4) != 0;
        public bool InOrder => (Flags & 1) != 0;
        public bool Dead => (Flags & 2) != 0;
        public bool Haste => (Flags & 4) != 0;
        public bool Slow => (Flags & 8) != 0;
        public bool Shown => (Flags & 0x10) != 0;
        /// <summary>Lane B193: Petrified (stone), matching native battle view flag bit 0x20.</summary>
        public bool Stone => (Flags & 0x20) != 0;
        /// <summary>Lane B272: Enemy overdrive bar flag (<c>MsGetChrLimitBarFlag</c> gates, bit 0x40).</summary>
        public bool LimitBar => (Flags & 0x40) != 0;
        /// <summary>
        /// Lane B292 / B334: not a combat target (native flag bit 0x80): its cursor flag <c>+0xdd9</c>
        /// (<c>STAT_CURSOR</c>, read by <c>MsGetCursorTarget</c>) is 0 (the airship's Cid and Magic Urn, Fire Rifles,
        /// the Oasis "???"), the monster slot is empty (<c>0xffff</c>) and left from an earlier battle, or (lane B334)
        /// the monster is an event object (<c>+0xddd</c> <c>STAT_EVENT_CHR != 0</c>: Spectral Keeper's glyph circles
        /// <c>m146</c>, Oblitzerator's Crane <c>m133</c>, Evrae Altana's Gate Locks <c>m162</c>/<c>m171</c>) that normal
        /// combat commands (<c>+0x1a</c> bit <c>0x800 == 0</c>) cannot target. Hidden combat parts (Sinscales, Gui
        /// Head/Arms, Mortibody, etc.) keep it clear. Always clear from an older library.
        /// </summary>
        public bool NotTarget => (Flags & 0x80) != 0;
        /// <summary>
        /// Lane B292: whether FFXU lists this battler at all (HP labels, enemy gauges, Lua <c>ffxu.state.battlers</c>):
        /// a real target. Party members FFXU lists only when shown (<see cref="Shown"/>).
        /// </summary>
        public bool Listed => !NotTarget && (Monster || Shown);
        /// <summary>Lane B272: 40-bit packed lasting status mask from actor <c>+0x606</c>, <c>+0x608..+0x614</c>, <c>+0x616</c>.</summary>
        public ulong StatusMask;
        /// <summary>Lane B272: true when this record came from a native view carrying <see cref="StatusMask"/> (<c>size >= 80</c>).</summary>
        public bool HasStatusMask;
        /// <summary>A real monster (slot 20 and up), never a duelist: what has Sensor data, a fiend's gauge and its picture.</summary>
        public bool Monster => Index >= FirstMonster;
        /// <summary>Its team in a duel: 0 A, 1 B; -1 for neither and in any other battle (<see cref="BattleSides.TeamOf"/>).</summary>
        public int Team => BattleSides.TeamOf(Index);
        /// <summary>It fights against the player at this screen: a monster, or in a duel one of the other team.</summary>
        public bool IsFoe => BattleSides.IsFoeOfViewer(Index);
    }

    public struct TurnInfo
    {
        public int Actor, Ticks;
    }

    public struct GrowthInfo
    {
        public int NextAp, Levels, Spent;
        public uint Ap;
    }

    /// <summary>A row of the gear held, as the results screen's exchange lists it (the game's equipment slot).</summary>
    public struct GearInfo
    {
        public int Id, NameRecord, Flags, Character, WornBy;
        public bool InUse;
        /// <summary>Somebody wears it: the game refuses to exchange it.</summary>
        public bool Worn => InUse && WornBy != 0xff;
    }

    /// <summary>A cell of the open command list (lane B21).</summary>
    public struct ListCell
    {
        /// <summary>The game's empty cell, drawn blank.</summary>
        public const int Empty = 0xff;
        public int Id;
        /// <summary><c>TOCheckBtlCommandUse</c>: below 0 the game greys it, -4 it draws nothing.</summary>
        public int Usable;
        public bool HasValue;
        public uint Value;
        /// <summary>It costs Overdrive gauge (the command's <c>limit_cost</c>): an Overdrive, not a Trigger Command.</summary>
        public bool Overdrive;
        /// <summary>
        /// A piece of gear's name record (the Weapon and Armor lists' <c>0x5000 + slot</c>, lane B28): its
        /// <c>w_name</c> record <c>| character &lt;&lt; 16 | kana &lt;&lt; 24</c> (<see cref="Interop.FfxGame.GearRecord"/>'s
        /// key); -1 for any other cell.
        /// </summary>
        public long Gear;
        public bool Blank => Id == Empty || Usable == -4;
        public bool Locked => !Blank && Usable < 0;
    }

    /// <summary>
    /// Lane B80: a piece of gear's equipment record (<c>g_Equipment</c>) as the comparison pane needs it. Reused
    /// storage: the view parses into it.
    /// </summary>
    public sealed class GearPiece
    {
        public const int Weapon = 0, Armor = 1, EmptyAbility = 0xff, UsualFormula = 1;
        /// <summary>The ID (<c>0x5000 + slot</c>).</summary>
        public int Id;
        /// <summary>0 weapon, 1 armour.</summary>
        public int Kind;
        /// <summary>The weapon's damage formula (1 the usual one), power and the crit bonus (weapon and armour add up).</summary>
        public int Formula, Power, Crit;
        /// <summary>Ability slots.</summary>
        public int Slots;
        /// <summary>Its name's key, as a list cell's <see cref="ListCell.Gear"/> (<see cref="UiText.GearName"/>); -1 none.</summary>
        public long Name = -1;
        /// <summary>The four auto-abilities, <c>0x8000 +</c> an <c>a_ability</c> id (<see cref="UiText.Kernel(int)"/> names them).</summary>
        public readonly int[] Abilities = { EmptyAbility, EmptyAbility, EmptyAbility, EmptyAbility };

        /// <summary>An ability slot that holds nothing (0xff, or 0 as treasure records have it).</summary>
        public static bool Empty(int ability) => ability == EmptyAbility || ability == 0 || (ability & 0xf000) != 0x8000;

        public bool Has(int ability)
        {
            if (Empty(ability)) return false;
            for (int i = 0; i < Abilities.Length; i++) if (Abilities[i] == ability) return true;
            return false;
        }

        public void CopyFrom(GearPiece o)
        {
            Id = o.Id; Kind = o.Kind; Formula = o.Formula; Power = o.Power; Crit = o.Crit; Slots = o.Slots; Name = o.Name;
            Array.Copy(o.Abilities, Abilities, Abilities.Length);
        }

        public bool SameAs(GearPiece o)
        {
            if (Id != o.Id || Kind != o.Kind || Formula != o.Formula || Power != o.Power || Crit != o.Crit || Slots != o.Slots || Name != o.Name) return false;
            for (int i = 0; i < Abilities.Length; i++) if (Abilities[i] != o.Abilities[i]) return false;
            return true;
        }
    }

    /// <summary>
    /// Lane B80: while the battle's Weapon or Armor list is open with its cursor on a piece of gear, that piece and
    /// the one the choosing character wears of its kind (view version 4).
    /// </summary>
    public sealed class GearCompare
    {
        public bool Open;
        /// <summary>0 weapon, 1 armour.</summary>
        public int Kind;
        public bool HasSelected, HasWorn;
        /// <summary>The cursor is on the piece worn.</summary>
        public bool OnWorn;
        public readonly GearPiece Selected = new(), Worn = new();

        public void Clear() { Open = HasSelected = HasWorn = OnWorn = false; }

        public void CopyFrom(GearCompare o)
        {
            Open = o.Open; Kind = o.Kind; HasSelected = o.HasSelected; HasWorn = o.HasWorn; OnWorn = o.OnWorn;
            Selected.CopyFrom(o.Selected); Worn.CopyFrom(o.Worn);
        }

        /// <summary>The same comparison (what the pane shows would not change).</summary>
        public bool SameAs(GearCompare o) =>
            Open == o.Open && Kind == o.Kind && HasSelected == o.HasSelected && HasWorn == o.HasWorn && OnWorn == o.OnWorn
            && (!HasSelected || Selected.SameAs(o.Selected)) && (!HasWorn || Worn.SameAs(o.Worn));
    }

    /// <summary>
    /// The open command list as the game lays it out (its record at <c>g_BtlActionDepth</c>): the columns its cursor
    /// moves through (Down moves <see cref="Columns"/> entries, Right one), its cells and their numbers.
    /// </summary>
    public sealed class CommandList
    {
        public const int MaxCells = 200;
        public bool Open;
        public int Depth, Kind, Window, Actor, Columns = 1, Rows, First, Cursor;
        /// <summary>
        /// Lane B28: the page the list is under, level 1's window kind (0xc the left page, 0xd the right one, another a
        /// main page command's list); 0 at the main page and in a view from before it.
        /// </summary>
        public int Page;
        /// <summary>The part whose number the cells carry: 2 item counts, 4 MP costs, 5 HP, 6 MP; 0 none.</summary>
        public int ValuePart;
        public int Count;
        public readonly ListCell[] Cells = new ListCell[MaxCells];

        public void Clear() { Open = false; Count = 0; Columns = 1; Cursor = -1; Page = 0; }

        /// <summary>
        /// The key tap that walks the game's cursor from <paramref name="from"/> toward <paramref name="to"/> in a list
        /// of <paramref name="count"/> entries in <paramref name="columns"/> columns (0 when there). The game's
        /// <c>dpad_move</c>: Up and Down move a whole line of entries, Left and Right one, clamped to the list. The
        /// column goes first while the cell it reaches exists (a line's edge isn't crossed by Left or Right in a
        /// grid); in a short last line the row goes first.
        /// </summary>
        public static int Step(int from, int to, int columns, int count = int.MaxValue)
        {
            if (from < 0 || to < 0 || from == to) return 0;
            if (columns < 1) columns = 1;
            int dc = to % columns - from % columns, dr = to / columns - from / columns;
            if (columns > 1 && dc != 0 && (from + dc < count || dr == 0)) return dc > 0 ? Right : Left;
            if (dr != 0) return dr > 0 ? Down : Up;
            return dc > 0 ? Right : Left;
        }

        /// <summary>The fewest taps from <paramref name="from"/> to <paramref name="to"/> in <paramref name="columns"/> columns.</summary>
        public static int Distance(int from, int to, int columns)
        {
            if (from < 0 || to < 0) return 0;
            if (columns < 1) columns = 1;
            return Math.Abs(to % columns - from % columns) + Math.Abs(to / columns - from / columns);
        }

        public const int Up = 0xc8, Down = 0xd0, Left = 0xcb, Right = 0xcd, Confirm = 0x1c;
    }

    /// <summary>
    /// The native battle view ("FXBV", native/include/ffx_unity_battle.h) parsed into reused storage: the turn order
    /// as the game's CTB window computes it, with and without the command being chosen.
    /// </summary>
    public sealed class BattleView
    {
        /// <summary>Lane B85: party swap availability from the game's own Change (0x3002) rules (header byte 51).</summary>
        public enum SwapAvailability
        {
            Unknown = -1,
            Allowed = 0,
            NoReserve = 1,
            Forbidden = 2,
            AeonActive = 3,
            Unavailable = 4,
        }

        /// <summary>Lane B85: a reserve party member eligible for Change (0xa), with live battle HP/MP/statuses.</summary>
        public sealed class ReserveMemberInfo
        {
            public int Index, Flags, Limit, LimitMax, Slot = -1, Hp, MaxHp, Mp, MaxMp;
            public readonly List<byte[]> Statuses = new List<byte[]>();
            /// <summary>
            /// Lane B284: the equipped weapon and armour model ids (<c>0x4000 | n</c>, 0 none), filled by
            /// <see cref="BattleData"/> from <c>ffxu_battle_reserve_gear</c> (not part of the "FXBV" bytes).
            /// </summary>
            public ushort WeaponModel, ArmourModel;
            public bool Dead => (Flags & 1) != 0;
            public bool Stone => (Flags & 2) != 0;
            public bool Haste => (Flags & 4) != 0;
            public bool Slow => (Flags & 8) != 0;
            public bool LimitFull => LimitMax > 0 && Limit >= LimitMax;
        }

        public const int MaxBattlers = 31, MaxTurns = 32, MaxCharacters = 18, MaxGear = 200, MaxWindow = 16, MaxReserve = 7, NoActor = 0xff;
        public const int MaxPartyTargets = 20, MaxMonsterTargets = 8;
        public uint Update, PreviewTargets, ActingTargets, WindowTargets, OverkillAp;
        public bool InBattle, HasPreview, CtbHidden;
        /// <summary>Lane B92 (version 5): true while battle status is active (1), false while ending or outside battle.</summary>
        public bool BattleActive;
        /// <summary>Lane B92 (version 5): true when <see cref="PartyTargets"/>/<see cref="MonsterTargets"/> hold the game's live target lists.</summary>
        public bool HasTargetLists;
        /// <summary>Lane B92 (version 5): the game's target group mode (<c>0x0133d0e0</c>: 0 single/ordered, 1 group, 2 whole side, 3 self).</summary>
        public int TargetMode;
        public int PartyTargetCount, MonsterTargetCount;
        public readonly uint[] PartyTargets = new uint[MaxPartyTargets];
        public readonly uint[] MonsterTargets = new uint[MaxMonsterTargets];
        public int PreviewActor = NoActor, PreviewRank, PreviewCommand = 0xffff;
        public int ActingActor = NoActor, ActingCommand = 0xffff, Overkills;
        public int BattlerCount, TurnCount, CharacterCount;
        /// <summary>The gear held, in the game's order: only while the results screen's exchange runs.</summary>
        public int GearCount;
        /// <summary>The rows of the game's own CTB window as it last arranged them: what the checks compare the bar with.</summary>
        public int WindowCount;
        public readonly TurnInfo[] Window = new TurnInfo[MaxWindow];
        public bool GearKana;
        /// <summary>
        /// Under water now (header byte 50, lane R8): <see cref="WaterBattle"/>, <see cref="WaterField"/>,
        /// <see cref="WaterEvent"/>, <see cref="WaterMap"/>; -1 from a library without it. Read in and out of battles.
        /// </summary>
        public int Water = -1;
        public const int WaterBattle = 1, WaterField = 2, WaterEvent = 4, WaterMap = 8;
        /// Lane B49: the game's target window keys (<c>g_BtlPadOrientation</c>, 0..3; -1 from a library that doesn't
        /// say): 0 and 1 walk the side with Up/Down and swap it with Left/Right, 2 and 3 the other way (<see cref="AimWalk"/>).
        /// </summary>
        public int CursorType = -1;
        public readonly GearInfo[] Gear = new GearInfo[MaxGear];
        public readonly BattlerInfo[] Battlers = new BattlerInfo[MaxBattlers];
        public readonly TurnInfo[] Order = new TurnInfo[MaxTurns], Preview = new TurnInfo[MaxTurns];
        public readonly GrowthInfo[] Growth = new GrowthInfo[MaxCharacters];
        /// <summary>Lane B85: party swap status for the choosing actor (header byte 51; Unknown from an older library).</summary>
        public SwapAvailability SwapStatus = SwapAvailability.Unknown;
        /// <summary>Lane B85: reserve party members available for Change (0xa) in the game's PARTY_EXTRA order.</summary>
        public int ReserveCount;
        public readonly ReserveMemberInfo[] Reserve = new ReserveMemberInfo[MaxReserve];
        /// <summary>The open command list (version 3 on; closed with an older library).</summary>
        public readonly CommandList List = new();
        /// <summary>Lane B80: the gear comparison while a Weapon or Armor list is open (version 4 on).</summary>
        public readonly GearCompare Compare = new();
        /// <summary>
        /// Lane B107: the pending gear spoil model ids (<c>0x4000 | n</c>) of the same update, filled by
        /// <see cref="BattleData"/> from <c>ffxu_battle_spoil_models</c> (not part of the "FXBV" bytes).
        /// </summary>
        public const int MaxSpoilModels = 8;
        public int SpoilModelCount;
        public readonly ushort[] SpoilModels = new ushort[MaxSpoilModels];
        /// <summary>
        /// Lane B430: one steal of the battle from the game's own hit record (Steal's item, Mug's item or gil):
        /// <see cref="Actor"/> is the thief's battler index; an item has <see cref="Item"/> and <see cref="Count"/>;
        /// stolen gil has <see cref="Gil"/>.
        /// </summary>
        public struct StolenInfo
        {
            public int Actor, Item, Count, Gil;
            public bool IsGil => Item == 0;
        }
        /// <summary>Lane B430: the most steals one battle keeps (the native side keeps the same number).</summary>
        public const int MaxStolen = 32;
        /// <summary>
        /// Lane B430: the battle's steals so far (the game pays them into the bag at once, so the results' own lists
        /// don't have them), filled by <see cref="BattleData"/> from <c>ffxu_battle_stolen</c> (not part of the
        /// "FXBV" bytes). Kept through the results screen, gone with the next battle.
        /// </summary>
        public int StolenCount;
        public readonly StolenInfo[] Stolen = new StolenInfo[MaxStolen];

        public BattleView()
        {
            for (int i = 0; i < MaxBattlers; i++) Battlers[i] = new BattlerInfo();
            for (int i = 0; i < MaxReserve; i++) Reserve[i] = new ReserveMemberInfo();
        }

        public void Clear()
        {
            InBattle = HasPreview = CtbHidden = BattleActive = HasTargetLists = false;
            TargetMode = PartyTargetCount = MonsterTargetCount = 0;
            PreviewActor = ActingActor = NoActor;
            PreviewCommand = ActingCommand = 0xffff;
            BattlerCount = TurnCount = Overkills = GearCount = WindowCount = ReserveCount = SpoilModelCount = StolenCount = 0;
            GearKana = false;
            Water = -1;
            CursorType = -1;
            SwapStatus = SwapAvailability.Unknown;
            PreviewTargets = ActingTargets = WindowTargets = OverkillAp = 0;
            List.Clear();
            Compare.Clear();
        }

        /// <summary>Bitmask of all battlers listed by the game for <paramref name="side"/> (0 party, 1 monsters); 0 without live lists.</summary>
        public uint SideTargetMask(int side)
        {
            if (!HasTargetLists) return 0;
            var masks = side == 1 ? MonsterTargets : PartyTargets;
            int count = side == 1 ? MonsterTargetCount : PartyTargetCount;
            uint combined = 0;
            for (int i = 0; i < count; i++) combined |= masks[i];
            return combined;
        }

        public BattlerInfo? Find(int index)
        {
            for (int i = 0; i < BattlerCount; i++)
                if (Battlers[i].Index == index) return Battlers[i];
            return null;
        }

        /// <summary>Whether <paramref name="slot"/> belongs to a battle actor in <see cref="Battlers"/>.</summary>
        public bool HasSlot(int slot)
        {
            if (slot < 0) return false;
            for (int i = 0; i < BattlerCount; i++)
                if (Battlers[i].Slot == slot) return true;
            return false;
        }

        public ReserveMemberInfo? FindReserve(int index)
        {
            for (int i = 0; i < ReserveCount; i++)
                if (Reserve[i].Index == index) return Reserve[i];
            return null;
        }

        /// <summary>The list shown: the command's preview while one is being chosen, as the game's window.</summary>
        public TurnInfo[] Shown => HasPreview ? Preview : Order;

        private static int U16(byte[] b, int o) => b[o] | b[o + 1] << 8;
        private static float F32(byte[] b, int o) => BitConverter.ToSingle(b, o);
        private static uint U32(byte[] b, int o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);
        private static ulong U64(byte[] b, int o) => U32(b, o) | ((ulong)U32(b, o + 4) << 32);

        /// <summary>
        /// Header byte 50 of a view (lane R8): the water bits, or -1 when the bytes are not a view or come from a
        /// library without them (0 there; set views carry 0x80).
        /// </summary>
        public static int WaterOf(byte[] b, int length)
        {
            if (length < 52 || U32(b, 0) != 0x56425846 || U16(b, 6) < 52) return -1;
            return (b[50] & 0x80) == 0 ? -1 : b[50] & 0x7f;
        }

        /// <summary>Reads <paramref name="length"/> bytes of a view; false (and cleared) when they are not one.</summary>
        public bool Parse(byte[] b, int length)
        {
            Clear();
            if (length < 48 || U32(b, 0) != 0x56425846) return false;
            // version 1 has no gear rows (bytes 34, 42 and 43 are 0 there) and none of the game's window
            int version = U16(b, 4);
            if (version < 1 || version > 6) return false;
            int header = U16(b, 6), battlers = b[30], turns = b[31], size = b[40], characters = b[41];
            if (header < 48 || length < header || size < 12) return false;
            int gear = version < 2 ? 0 : U16(b, 34), gearSize = version < 2 ? 0 : b[43];
            int window = version < 2 || header < 49 ? 0 : b[48];
            if (gear > 0 && gearSize < 8) return false;
            // version 3: the open command list (header bytes 52..67), its cells after gear
            bool hasList = version >= 3 && header >= 68;
            int cells = hasList ? U16(b, 64) : 0, cellSize = hasList ? b[66] : 0;
            if (cells > 0 && cellSize < 8) return false;
            // version 4 (lane B80): the gear comparison block after the cells (header bytes 68..71)
            bool hasCompare = version >= 4 && header >= 72 && b[68] != 0;
            int compareSize = hasCompare ? b[69] : 0, pieceSize = hasCompare ? b[70] : 0;
            if (hasCompare && (pieceSize < 20 || compareSize < 4 + 2 * pieceSize)) return false;
            // version 5 (lane B92): the game's target lists (header bytes 72..75); version 6 (lane B85) reserve records follow them
            bool hasTargetsHeader = version >= 5 && header >= 76;
            int partyTargets = hasTargetsHeader ? b[72] : 0, monsterTargets = hasTargetsHeader ? b[73] : 0;
            if (partyTargets > MaxPartyTargets || monsterTargets > MaxMonsterTargets) return false;
            if (length < header + battlers * size + 8 * turns + 12 * characters + 4 * window + gear * gearSize + cells * cellSize + compareSize + 4 * (partyTargets + monsterTargets)) return false;
            Update = U32(b, 8);
            InBattle = b[12] != 0; HasPreview = b[13] != 0; PreviewActor = b[14]; PreviewRank = b[15];
            PreviewTargets = U32(b, 16); PreviewCommand = U16(b, 20); ActingActor = b[22]; CtbHidden = b[23] != 0;
            ActingTargets = U32(b, 24); ActingCommand = U16(b, 28); Overkills = U16(b, 32); OverkillAp = U32(b, 36);
            WindowTargets = U32(b, 44);
            CursorType = header >= 50 && (b[49] & 0x80) != 0 ? b[49] & 3 : -1;
            SwapStatus = header >= 52 && (b[51] & 0x80) != 0 ? (SwapAvailability)(b[51] & 0x7f) : SwapAvailability.Unknown;
            BattlerCount = Math.Min(battlers, MaxBattlers);
            for (int i = 0; i < BattlerCount; i++)
            {
                int o = header + i * size;
                var x = Battlers[i];
                x.Index = b[o]; x.Flags = b[o + 1]; x.IconType = b[o + 2]; x.IconNumber = b[o + 3];
                x.Id = U16(b, o + 4); x.Slot = (short)U16(b, o + 6); x.Ctb = b[o + 8]; x.Tick = b[o + 10]; x.ExtraFlags = b[o + 11];
                x.NameLength = Math.Min(Math.Min((int)b[o + 9], BattlerInfo.NameBytes), size - 12);
                Array.Copy(b, o + 12, x.Name, 0, x.NameLength);
                bool limits = size >= 12 + BattlerInfo.NameBytes + 3;
                x.Limit = limits ? b[o + 52] : 0; x.LimitMax = limits ? b[o + 53] : 0; x.Left = limits ? b[o + 54] : 0;
                x.HasHead = size >= 72 && b[o + 55] == 1;
                x.HeadX = x.HasHead ? F32(b, o + 56) : 0; x.HeadY = x.HasHead ? F32(b, o + 60) : 0;
                x.HeadZ = x.HasHead ? F32(b, o + 64) : 0; x.Feet = x.HasHead ? F32(b, o + 68) : 0;
                x.HasStatusMask = size >= 80;
                x.StatusMask = x.HasStatusMask ? U64(b, o + 72) : 0UL;
                x.HasOverkillValues = size >= 88;
                x.OverkillThreshold = x.HasOverkillValues ? (int)U32(b, o + 80) : 0;
                x.OverkillLeft = x.HasOverkillValues ? (int)U32(b, o + 84) : 0;
                x.HasStatusCounters = size >= 104;
                if (x.HasStatusCounters)
                {
                    x.DoomCounter = b[o + 88];
                    x.DoomCounterInit = b[o + 89];
                    for (int k = 0; k < BattlerInfo.StatusCounterCount; k++)
                        x.StatusCounters[k] = b[o + 90 + k];
                }
                else
                {
                    x.DoomCounter = 0;
                    x.DoomCounterInit = 0;
                    for (int k = 0; k < BattlerInfo.StatusCounterCount; k++)
                        x.StatusCounters[k] = 0;
                }
            }
            int at = header + battlers * size;
            TurnCount = Math.Min(turns, MaxTurns);
            for (int k = 0; k < TurnCount; k++)
            {
                Order[k].Actor = b[at + 4 * k]; Order[k].Ticks = U16(b, at + 4 * k + 2);
                int p = at + 4 * (turns + k);
                Preview[k].Actor = b[p]; Preview[k].Ticks = U16(b, p + 2);
            }
            at += 8 * turns;
            CharacterCount = Math.Min(characters, MaxCharacters);
            for (int c = 0; c < CharacterCount; c++)
            {
                int o = at + 12 * c;
                Growth[c].NextAp = (int)U32(b, o); Growth[c].Ap = U32(b, o + 4);
                Growth[c].Levels = b[o + 8]; Growth[c].Spent = b[o + 9];
            }
            at += 12 * characters;
            WindowCount = Math.Min(window, MaxWindow);
            for (int k = 0; k < WindowCount; k++)
            {
                Window[k].Actor = b[at + 4 * k]; Window[k].Ticks = U16(b, at + 4 * k + 2);
            }
            at += 4 * window;
            GearKana = version >= 2 && b[42] != 0;
            Water = WaterOf(b, length);
            GearCount = Math.Min(gear, MaxGear);
            for (int k = 0; k < GearCount; k++)
            {
                int o = at + gearSize * k;
                Gear[k].Id = U16(b, o); Gear[k].NameRecord = U16(b, o + 2); Gear[k].InUse = b[o + 4] != 0;
                Gear[k].Flags = b[o + 5]; Gear[k].Character = b[o + 6]; Gear[k].WornBy = b[o + 7];
            }
            at += gear * gearSize;
            if (hasList && b[52] != 0)
            {
                var l = List;
                l.Open = true; l.Depth = (sbyte)b[53]; l.Kind = b[54]; l.Window = b[55]; l.Actor = b[56];
                l.Columns = Math.Max(1, (int)b[57]); l.Rows = b[58]; l.ValuePart = b[59];
                l.First = (short)U16(b, 60); l.Cursor = (short)U16(b, 62); l.Page = b[67];
                l.Count = Math.Min(cells, CommandList.MaxCells);
                for (int k = 0; k < l.Count; k++)
                {
                    int o = at + cellSize * k;
                    ref var c = ref l.Cells[k];
                    c.Id = U16(b, o); c.Usable = (sbyte)b[o + 2]; c.HasValue = (b[o + 3] & 1) != 0; c.Overdrive = (b[o + 3] & 2) != 0; c.Value = U32(b, o + 4);
                    uint record = cellSize >= 12 ? U32(b, o + 8) : 0;
                    c.Gear = (record & 0x8000_0000u) != 0 ? record & 0x1ff_ffff : -1;
                }
            }
            at += cells * cellSize;
            if (hasCompare)
            {
                var g = Compare;
                g.Open = true; g.Kind = b[at] == 0 ? GearPiece.Weapon : GearPiece.Armor;
                g.HasSelected = (b[at + 1] & 1) != 0; g.HasWorn = (b[at + 1] & 2) != 0; g.OnWorn = (b[at + 1] & 4) != 0;
                Piece(b, at + 4, g.Selected);
                Piece(b, at + 4 + pieceSize, g.Worn);
                at += compareSize;
            }
            BattleActive = hasTargetsHeader ? (b[75] & 2) != 0 : InBattle;
            HasTargetLists = hasTargetsHeader && (b[75] & 1) != 0;
            TargetMode = hasTargetsHeader ? b[74] : 0;
            PartyTargetCount = partyTargets;
            for (int k = 0; k < partyTargets; k++) PartyTargets[k] = U32(b, at + 4 * k);
            at += 4 * partyTargets;
            MonsterTargetCount = monsterTargets;
            for (int k = 0; k < monsterTargets; k++) MonsterTargets[k] = U32(b, at + 4 * k);
            at += 4 * monsterTargets;
            // version 6 (lane B85): reserve party members follow B92 target masks (header byte 71 = count; 0 in v4/v5)
            int reserveTotal = version >= 6 && header >= 76 ? b[71] : 0;
            ReserveCount = 0;
            for (int r = 0; r < reserveTotal; r++)
            {
                if (at + 24 > length) { Clear(); return false; }
                int statusCount = b[at + 6];
                if (r < MaxReserve)
                {
                    var rm = Reserve[ReserveCount++];
                    rm.WeaponModel = rm.ArmourModel = 0;
                    rm.Index = b[at]; rm.Flags = b[at + 1]; rm.Limit = b[at + 2]; rm.LimitMax = b[at + 3];
                    rm.Slot = (short)U16(b, at + 4);
                    rm.Hp = (int)U32(b, at + 8); rm.MaxHp = (int)U32(b, at + 12);
                    rm.Mp = (int)U32(b, at + 16); rm.MaxMp = (int)U32(b, at + 20);
                    at += 24;
                    if (!ReadStatuses(b, length, ref at, statusCount, rm.Statuses)) { Clear(); return false; }
                }
                else
                {
                    at += 24;
                    for (int si = 0; si < statusCount; si++)
                    {
                        if (at >= length) { Clear(); return false; }
                        int n = b[at++];
                        if (at + n > length) { Clear(); return false; }
                        at += n;
                    }
                }
            }
            return true;
        }

        private static byte[] CopyBytesIfChanged(byte[] existing, byte[] src, int offset, int len)
        {
            if (len <= 0) return Array.Empty<byte>();
            if (existing.Length == len)
            {
                bool same = true;
                for (int i = 0; i < len; i++)
                    if (existing[i] != src[offset + i]) { same = false; break; }
                if (same) return existing;
            }
            var copy = new byte[len];
            Buffer.BlockCopy(src, offset, copy, 0, len);
            return copy;
        }

        private static bool ReadStatuses(byte[] b, int length, ref int at, int count, List<byte[]> dst)
        {
            if (count == 0) { dst.Clear(); return true; }
            if (dst.Count > count) dst.RemoveRange(count, dst.Count - count);
            for (int i = 0; i < count; i++)
            {
                if (at >= length) return false;
                int n = b[at++];
                if (at + n > length) return false;
                if (i < dst.Count) dst[i] = CopyBytesIfChanged(dst[i], b, at, n);
                else dst.Add(CopyBytesIfChanged(Array.Empty<byte>(), b, at, n));
                at += n;
            }
            return true;
        }

        private static void Piece(byte[] b, int o, GearPiece p)
        {
            p.Id = U16(b, o); p.Kind = b[o + 2]; p.Formula = b[o + 3];
            uint record = U32(b, o + 4);
            p.Name = (record & 0x8000_0000u) != 0 ? record & 0x1ff_ffff : -1;
            p.Power = b[o + 8]; p.Crit = b[o + 9]; p.Slots = b[o + 10];
            for (int i = 0; i < 4; i++) p.Abilities[i] = U16(b, o + 12 + 2 * i);
        }
    }

    /// <summary>
    /// Lane B92: builds the target list for the open command directly from the game's own target arrays
    /// (<c>TOBtlMakeTargetTargetBit</c>: party masks <c>0x0133d180</c>, monster masks <c>0x0133d1d4</c>, in cursor
    /// order), never filtering monsters by <see cref="Battler.Exists"/> (<c>+0xdd2</c>, <c>STAT_EXIST_FLAG</c>),
    /// which scripts clear on respawning/minion parts such as Sinspawn Echuilles's Sinscales.
    /// </summary>
    public static class TargetList
    {
        public const int MaxTargetActors = 28;

        /// <summary>
        /// Checks only (<c>--selftest-revive-targets --revive-fallback</c>): build the lists as with an older native
        /// library that has no FXBV v5 target lists, so a live run reaches that path too.
        /// </summary>
        internal static bool ForceFallback;

        /// <summary>
        /// Fills <paramref name="ids"/> with the current side's targetable battler indices (in the game's cursor order)
        /// and <paramref name="otherIds"/> with the other side's when <see cref="BattleTarget.Switchable"/> is set.
        /// Returns the active row index in <paramref name="ids"/>, or -1 for whole-side / no single selection.
        /// </summary>
        public static int Build(BattleView view, BattleTarget target, System.Collections.Generic.IReadOnlyList<Battler> battlers,
            System.Collections.Generic.List<int> ids, System.Collections.Generic.List<int> otherIds)
        {
            ids.Clear();
            otherIds.Clear();
            if (view.HasTargetLists && !ForceFallback)
            {
                bool monsters = target.Side == 1;
                AppendMasks(monsters ? view.MonsterTargets : view.PartyTargets,
                    monsters ? view.MonsterTargetCount : view.PartyTargetCount, ids);
                if (target.Switchable)
                    AppendMasks(monsters ? view.PartyTargets : view.MonsterTargets,
                        monsters ? view.PartyTargetCount : view.MonsterTargetCount, otherIds);
            }
            else
            {
                // Older native library (FXBV < 5): fall back to snapshot battlers without dropping monsters that
                // cleared +0xdd2 (STAT_EXIST_FLAG).
                bool deadOk = DeadAimed(target, battlers);
                for (int i = 0; i < battlers.Count; i++)
                {
                    var b = battlers[i];
                    if (b.Index >= MaxTargetActors) continue;
                    bool targeted = (target.Mask & (1u << b.Index)) != 0;
                    if (b.Dead && !targeted && !deadOk) continue;
                    if (b.Index < BattlerInfo.FirstMonster && !b.Exists && !targeted) continue;
                    bool onSide = (b.Index >= BattlerInfo.FirstMonster) == (target.Side == 1);
                    if (onSide) ids.Add(b.Index);
                    else if (target.Switchable) otherIds.Add(b.Index);
                }
            }
            int aimed = PopCount(target.Mask);
            if (aimed > 1) return -1;
            if (target.Character < MaxTargetActors)
            {
                int row = ids.IndexOf(target.Character);
                if (row >= 0) return row;
            }
            if (aimed == 1)
            {
                for (int bit = 0; bit < MaxTargetActors; bit++)
                    if ((target.Mask & (1u << bit)) != 0) return ids.IndexOf(bit);
            }
            return -1;
        }

        /// <summary>Whether <paramref name="actor"/> is a legal target for the currently open target pick.</summary>
        public static bool IsTargetable(BattleView view, BattleTarget target, System.Collections.Generic.IReadOnlyList<Battler> battlers, int actor)
        {
            if (!target.Open || actor < 0 || actor >= MaxTargetActors) return false;
            if (view.HasTargetLists && !ForceFallback)
            {
                uint bit = 1u << actor;
                if ((view.SideTargetMask(target.Side) & bit) != 0) return true;
                return target.Switchable && (view.SideTargetMask(target.Side ^ 1) & bit) != 0;
            }
            bool onSide = (actor >= BattlerInfo.FirstMonster) == (target.Side == 1);
            if (!onSide && !target.Switchable) return false;
            for (int i = 0; i < battlers.Count; i++)
            {
                var b = battlers[i];
                if (b.Index != actor) continue;
                bool targeted = (target.Mask & (1u << actor)) != 0;
                if (b.Dead && !targeted && !DeadAimed(target, battlers)) return false;
                return b.Index >= BattlerInfo.FirstMonster || b.Exists || targeted;
            }
            return false;
        }

        /// <summary>
        /// Without the game's target lists (FXBV &lt; 5): whether this pick takes KO'd battlers. The game's dead mask
        /// (<c>0x0133d168</c>) is all ones only for a command with flag 0x40 in its record's <c>+0x1a</c> (Phoenix Down,
        /// Life, Revive: <c>TOBtlMakeTargetCommandBit</c>); otherwise only the living get a bit
        /// (<c>TOBtlMakeTargetChrStatusBit</c>). Two signs of it, both the game's own: a KO'd battler under the cursor,
        /// where <c>TOBtlSetNextAction</c> starts such a pick, and the game's list for the cursor's side
        /// (<c>target.Count</c>, <c>TOBtlMakeTargetTargetBit</c>) holding more entries than the side has living
        /// battlers. The second keeps the KO'd rows listed once the cursor moves onto a living ally (a revive item
        /// takes the living too). Then every KO'd battler of the side is a target, not only the one the cursor is on.
        /// </summary>
        private static bool DeadAimed(BattleTarget target, System.Collections.Generic.IReadOnlyList<Battler> battlers)
        {
            if (target.Mask == 0) return false;
            int living = 0;
            bool koOnSide = false;
            for (int i = 0; i < battlers.Count; i++)
            {
                var b = battlers[i];
                if (b.Index >= MaxTargetActors) continue;
                if (b.Dead && (target.Mask & (1u << b.Index)) != 0) return true;
                bool monster = b.Index >= BattlerInfo.FirstMonster;
                if (monster != (target.Side == 1) || (!monster && !b.Exists)) continue;
                if (b.Dead) koOnSide = true; else living++;
            }
            return koOnSide && target.Count > living;
        }

        private static void AppendMasks(uint[] masks, int count, System.Collections.Generic.List<int> dst)
        {
            for (int k = 0; k < count; k++)
            {
                uint mask = masks[k];
                if (mask == 0) continue;
                for (int bit = 0; bit < MaxTargetActors; bit++)
                    if ((mask & (1u << bit)) != 0 && !dst.Contains(bit)) dst.Add(bit);
            }
        }

        private static int PopCount(uint mask)
        {
            int n = 0;
            for (; mask != 0; mask &= mask - 1) n++;
            return n;
        }
    }

    /// <summary>
    /// The turn order bar's rows. A row is one turn: its actor, the time to it in ticks, and what the command being
    /// chosen changes about it (the game shows the changed list; this also says what changed).
    /// </summary>
    public sealed class CtbModel
    {
        public const int MaxRows = 12;
        /// <summary>The ticks one colour band of the game's bar holds; the icon stops moving after the first.</summary>
        public const int Band = 20;

        public struct Row
        {
            public int Actor, Occurrence, Ticks;
            /// <summary>Places gained (positive: sooner) against the order without the command; 0 unchanged or new.</summary>
            public int Moved;
            /// <summary>Ticks added (delay, a slow action) or removed against the order without the command.</summary>
            public int TicksChanged;
            /// <summary>Its turn now: the actor choosing or acting.</summary>
            public bool Current;
            /// <summary>Where the actor choosing lands after this action.</summary>
            public bool Landing;
            /// <summary>The command being chosen aims at this actor.</summary>
            public bool Target;
            /// <summary>The turn being taken now: its command runs (the game's list has already moved on).</summary>
            public bool Acting;
            public int Key => Actor << 8 | Occurrence;
        }

        public readonly Row[] Rows = new Row[MaxRows];
        public int Count;
        public bool Previewing;
        public int Chooser = BattleView.NoActor;
        private readonly int[] _seen = new int[256], _seenBase = new int[256];

        /// <summary>The fill of colour band <paramref name="band"/> (0..2) of a row <paramref name="ticks"/> away, 0..1.</summary>
        public static float BandFill(int ticks, int band) => Math.Clamp(ticks - band * Band, 0, Band) / (float)Band;

        /// <summary>How far along the first band the avatar sits, 0..1 (the game's icon: <c>min(ticks, 20)</c>).</summary>
        public static float Shift(int ticks) => BandFill(ticks, 0);

        public void Build(BattleView v, uint targets, int rows)
        {
            Count = 0;
            // while a command runs the game still lists with it, but nothing is being chosen: no changes to mark
            Previewing = v.InBattle && v.HasPreview && v.ActingActor == BattleView.NoActor;
            Chooser = Previewing ? v.PreviewActor : BattleView.NoActor;
            if (!v.InBattle) return;
            Array.Clear(_seen, 0, _seen.Length);
            var shown = v.Shown;
            int limit = Math.Min(rows, MaxRows);
            // While a command runs its user has already paid for it: the game's list starts at the next turn.
            // The turn being taken stays on top, as the same row it was while the command was chosen.
            bool running = v.ActingActor != BattleView.NoActor && v.TurnCount > 0
                && !(shown[0].Actor == v.ActingActor && shown[0].Ticks == 0);
            if (running && limit > 0)
            {
                ref var row = ref Rows[Count++];
                row = default;
                row.Actor = v.ActingActor; row.Occurrence = _seen[v.ActingActor]++;
                row.Current = row.Acting = true;
            }
            for (int k = 0; k < v.TurnCount && Count < limit && shown[k].Actor != BattleView.NoActor; k++)
            {
                int actor = shown[k].Actor, occurrence = _seen[actor]++;
                ref var row = ref Rows[Count++];
                row.Actor = actor; row.Occurrence = occurrence; row.Ticks = shown[k].Ticks;
                row.Acting = false;
                row.Current = !running && k == 0;
                row.Landing = Previewing && actor == Chooser && occurrence == 1;
                row.Target = actor < 32 && (targets & 1u << actor) != 0;
                row.Moved = row.TicksChanged = 0;
                if (!Previewing) continue;
                // the same turn in the order as it stands
                Array.Clear(_seenBase, 0, _seenBase.Length);
                for (int j = 0; j < v.TurnCount && v.Order[j].Actor != BattleView.NoActor; j++)
                {
                    int other = v.Order[j].Actor;
                    if (_seenBase[other]++ != occurrence || other != actor) continue;
                    row.Moved = j - k; row.TicksChanged = row.Ticks - v.Order[j].Ticks;
                    break;
                }
            }
        }
    }

    /// <summary>
    /// The letters that tell same-named fiends apart. The game letters fiends only in its CTB icons (a counter per
    /// icon kind, in the order they appear: actor <c>+0x5c3</c>); here two or more of one name get A, B, C in that
    /// order wherever they are named, and keep their letter until the battle ends.
    /// </summary>
    public sealed class FiendLetters
    {
        private readonly string?[] _name = new string?[BattleView.MaxBattlers];
        private readonly int[] _letter = new int[BattleView.MaxBattlers];
        private readonly int[] _order = new int[BattleView.MaxBattlers];

        public FiendLetters() => Reset();

        public void Reset()
        {
            for (int i = 0; i < _letter.Length; i++) { _letter[i] = -1; _name[i] = null; _order[i] = 0; }
        }

        /// <summary>Battler <paramref name="index"/>'s letter (0 = A), -1 without one.</summary>
        public int Of(int index) => (uint)index < (uint)_letter.Length ? _letter[index] : -1;

        public static string Suffix(int letter) => letter < 0 ? "" : letter < 26 ? " " + (char)('A' + letter) : " " + (letter + 1);

        /// <summary>
        /// Fiend <paramref name="index"/> is in the battle under <paramref name="name"/>, numbered
        /// <paramref name="number"/> by the game. True when any fiend's letter changed.
        /// </summary>
        public bool See(int index, string name, int number)
        {
            if ((uint)index >= (uint)_letter.Length || index < BattlerInfo.FirstMonster || name.Length == 0) return false;
            if (_name[index] == name) return false;
            _name[index] = name; _letter[index] = -1; _order[index] = number << 8 | index;
            int same = 0;
            for (int i = 0; i < _name.Length; i++) if (_name[i] == name) same++;
            if (same < 2) return false;
            // the unlettered ones of this name, in the game's order, take the next free letters
            while (true)
            {
                int next = -1, used = 0;
                for (int i = 0; i < _name.Length; i++)
                {
                    if (_name[i] != name) continue;
                    if (_letter[i] >= 0) used |= 1 << _letter[i];
                    else if (next < 0 || _order[i] < _order[next]) next = i;
                }
                if (next < 0) return true;
                int letter = 0;
                while (letter < 30 && (used & 1 << letter) != 0) letter++;
                _letter[next] = letter;
            }
        }
    }

    /// <summary>
    /// What the results screen shows, kept across the count: the game counts each character's AP (and the gil) down
    /// to nothing, so the amounts earned are what was left when the screen opened. The game also takes its
    /// character rows away once they are counted; here they stay until the screen closes.
    /// </summary>
    public sealed class ResultsModel
    {
        public const int MaxMembers = 8;

        public struct Member
        {
            public int Character, Levels, LevelsGained, NextAp;
            public uint Earned, Left, Ap;
            public bool InParty, LevelUp;
            public uint Counted => Earned - Math.Min(Earned, Left);
            /// <summary>The share of the earned AP counted so far, 0..1.</summary>
            public float Progress => Earned == 0 ? 1 : Counted / (float)Earned;
            /// <summary>How full the bar to the next sphere level is, 0..1.</summary>
            public float Fill => NextAp <= 0 ? 1 : Math.Clamp(Ap / (float)NextAp, 0f, 1f);
            public long ToNext => NextAp <= 0 ? 0 : Math.Max(0L, NextAp - (long)Ap);
        }

        public readonly Member[] Members = new Member[MaxMembers];
        public int Count, Overkills;
        public bool Open, GearFull;
        public uint GilWon, GilLeft, GilStep, OverkillAp;
        public uint GilCounted => GilWon - Math.Min(GilWon, GilLeft);
        public float GilProgress => GilWon == 0 ? 1 : GilCounted / (float)GilWon;
        public bool ApDone { get; private set; }
        public bool Done => ApDone && GilLeft == 0;
        private readonly uint[] _earned = new uint[BattleView.MaxCharacters];
        private readonly int[] _levels = new int[BattleView.MaxCharacters];
        private bool _was;
        private int _overkills;
        private uint _overkillAp;

        public static uint ApLeft(BattleEnd e, int character) =>
            character >= 0 && 4 * character + 4 <= e.Ap.Length ? BitConverter.ToUInt32(e.Ap, 4 * character) : 0;

        /// <summary>
        /// Overkills are counted while the battle runs: its end clears the battle's own state, and the results
        /// open only after it. They are forgotten when the results close.
        /// </summary>
        public void Battle(BattleView v)
        {
            if (v.InBattle) { _overkills = v.Overkills; _overkillAp = v.OverkillAp; }
        }

        public void Update(BattleEnd e, BattleView v, bool removeMissing = false)
        {
            Open = e.Open;
            if (!Open)
            {
                if (_was) { _overkills = 0; _overkillAp = 0; }
                _was = false; Count = 0;
                return;
            }
            if (!_was)
            {
                _was = true;
                Array.Clear(_earned, 0, _earned.Length);
                for (int c = 0; c < _levels.Length; c++) _levels[c] = c < v.CharacterCount ? v.Growth[c].Levels : -1;
            }
            Overkills = _overkills; OverkillAp = _overkillAp;
            GilWon = e.GilWon; GilLeft = Math.Min(e.GilLeft, e.GilWon); GilStep = e.GilStep; GearFull = e.GearFull;
            if (removeMissing)
            {
                int write = 0;
                for (int i = 0; i < Count; i++)
                {
                    bool keep = false;
                    foreach (var row in e.Rows)
                        if (row.Kind is not (0 or 5) && row.Character == Members[i].Character) { keep = true; break; }
                    if (keep) Members[write++] = Members[i];
                }
                Count = write;
            }
            // a row the game draws joins the list; it stays when the game's own row has gone
            foreach (var row in e.Rows)
            {
                int c = row.Character;
                if (row.Kind is 0 or 5 || c < 0 || c >= _earned.Length || Find(c) >= 0 || Count == MaxMembers) continue;
                Members[Count] = default;
                Members[Count++].Character = c;
            }
            for (int i = 0; i < Count; i++) Members[i].LevelUp = false;
            foreach (var row in e.Rows)
            {
                int at = Find(row.Character);
                if (at < 0 || row.Kind is 0 or 5) continue;
                Members[at].InParty = row.InParty; Members[at].LevelUp = row.Flash > 0;
            }
            ApDone = true;
            for (int i = 0; i < Count; i++)
            {
                ref var m = ref Members[i];
                int c = m.Character;
                uint left = ApLeft(e, c);
                if (left > _earned[c]) _earned[c] = left;
                if (left > 0) ApDone = false;
                m.Left = left; m.Earned = _earned[c];
                var growth = c < v.CharacterCount ? v.Growth[c] : default;
                m.NextAp = growth.NextAp; m.Ap = growth.Ap; m.Levels = growth.Levels;
                if (_levels[c] < 0) _levels[c] = growth.Levels;
                m.LevelsGained = Math.Max(0, growth.Levels - _levels[c]);
            }
        }

        private int Find(int character)
        {
            for (int i = 0; i < Count; i++) if (Members[i].Character == character) return i;
            return -1;
        }
    }
}
