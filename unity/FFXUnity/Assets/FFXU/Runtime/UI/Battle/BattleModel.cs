#nullable enable
using System;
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
        public const int FirstMonster = 20, NameBytes = 40;
        public int Index, Flags, IconType, IconNumber, Id, Slot = -1, Ctb, Tick;
        public readonly byte[] Name = new byte[NameBytes];
        public int NameLength;
        public bool InOrder => (Flags & 1) != 0;
        public bool Dead => (Flags & 2) != 0;
        public bool Haste => (Flags & 4) != 0;
        public bool Slow => (Flags & 8) != 0;
        public bool Shown => (Flags & 0x10) != 0;
        public bool Monster => Index >= FirstMonster;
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

    /// <summary>
    /// The native battle view ("FXBV", native/include/ffx_unity_battle.h) parsed into reused storage: the turn order
    /// as the game's CTB window computes it, with and without the command being chosen.
    /// </summary>
    public sealed class BattleView
    {
        public const int MaxBattlers = 31, MaxTurns = 32, MaxCharacters = 18, MaxGear = 200, MaxWindow = 16, NoActor = 0xff;
        public uint Update, PreviewTargets, ActingTargets, WindowTargets, OverkillAp;
        public bool InBattle, HasPreview, CtbHidden;
        public int PreviewActor = NoActor, PreviewRank, PreviewCommand = 0xffff;
        public int ActingActor = NoActor, ActingCommand = 0xffff, Overkills;
        public int BattlerCount, TurnCount, CharacterCount;
        /// <summary>The gear held, in the game's order: only while the results screen's exchange runs.</summary>
        public int GearCount;
        /// <summary>The rows of the game's own CTB window as it last arranged them: what the checks compare the bar with.</summary>
        public int WindowCount;
        public readonly TurnInfo[] Window = new TurnInfo[MaxWindow];
        public bool GearKana;
        public readonly GearInfo[] Gear = new GearInfo[MaxGear];
        public readonly BattlerInfo[] Battlers = new BattlerInfo[MaxBattlers];
        public readonly TurnInfo[] Order = new TurnInfo[MaxTurns], Preview = new TurnInfo[MaxTurns];
        public readonly GrowthInfo[] Growth = new GrowthInfo[MaxCharacters];

        public BattleView()
        {
            for (int i = 0; i < MaxBattlers; i++) Battlers[i] = new BattlerInfo();
        }

        public void Clear()
        {
            InBattle = HasPreview = CtbHidden = false;
            PreviewActor = ActingActor = NoActor;
            PreviewCommand = ActingCommand = 0xffff;
            BattlerCount = TurnCount = Overkills = GearCount = WindowCount = 0;
            GearKana = false;
            PreviewTargets = ActingTargets = WindowTargets = OverkillAp = 0;
        }

        public BattlerInfo? Find(int index)
        {
            for (int i = 0; i < BattlerCount; i++)
                if (Battlers[i].Index == index) return Battlers[i];
            return null;
        }

        /// <summary>The list shown: the command's preview while one is being chosen, as the game's window.</summary>
        public TurnInfo[] Shown => HasPreview ? Preview : Order;

        private static int U16(byte[] b, int o) => b[o] | b[o + 1] << 8;
        private static uint U32(byte[] b, int o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);

        /// <summary>Reads <paramref name="length"/> bytes of a view; false (and cleared) when they are not one.</summary>
        public bool Parse(byte[] b, int length)
        {
            Clear();
            if (length < 48 || U32(b, 0) != 0x56425846) return false;
            // version 1 has no gear rows (bytes 34, 42 and 43 are 0 there) and none of the game's window
            int version = U16(b, 4);
            if (version != 1 && version != 2) return false;
            int header = U16(b, 6), battlers = b[30], turns = b[31], size = b[40], characters = b[41];
            int gear = version < 2 ? 0 : U16(b, 34), gearSize = version < 2 ? 0 : b[43];
            int window = version < 2 || header < 49 ? 0 : b[48];
            if (header < 48 || size < 12 || gear > 0 && gearSize < 8) return false;
            if (length < header + battlers * size + 8 * turns + 12 * characters + 4 * window + gear * gearSize) return false;
            Update = U32(b, 8);
            InBattle = b[12] != 0; HasPreview = b[13] != 0; PreviewActor = b[14]; PreviewRank = b[15];
            PreviewTargets = U32(b, 16); PreviewCommand = U16(b, 20); ActingActor = b[22]; CtbHidden = b[23] != 0;
            ActingTargets = U32(b, 24); ActingCommand = U16(b, 28); Overkills = U16(b, 32); OverkillAp = U32(b, 36);
            WindowTargets = U32(b, 44);
            BattlerCount = Math.Min(battlers, MaxBattlers);
            for (int i = 0; i < BattlerCount; i++)
            {
                int o = header + i * size;
                var x = Battlers[i];
                x.Index = b[o]; x.Flags = b[o + 1]; x.IconType = b[o + 2]; x.IconNumber = b[o + 3];
                x.Id = U16(b, o + 4); x.Slot = (short)U16(b, o + 6); x.Ctb = b[o + 8]; x.Tick = b[o + 10];
                x.NameLength = Math.Min(Math.Min((int)b[o + 9], BattlerInfo.NameBytes), size - 12);
                Array.Copy(b, o + 12, x.Name, 0, x.NameLength);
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
            GearCount = Math.Min(gear, MaxGear);
            for (int k = 0; k < GearCount; k++)
            {
                int o = at + gearSize * k;
                Gear[k].Id = U16(b, o); Gear[k].NameRecord = U16(b, o + 2); Gear[k].InUse = b[o + 4] != 0;
                Gear[k].Flags = b[o + 5]; Gear[k].Character = b[o + 6]; Gear[k].WornBy = b[o + 7];
            }
            return true;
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

        public void Update(BattleEnd e, BattleView v)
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
