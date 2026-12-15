#nullable enable
// FFXU (lane B432, smart-autobattle): zero-allocation parser for the native "FXAB" record
// (native/include/ffx_unity_battle.h, ffxu_autobattle_state).
using System;

namespace FFXU.Runtime.UI.Battle
{
    public struct AutoBattleEnemy
    {
        public int Index;
        public byte Traits;
        public int MonsterId;
        public int Evasion;
        public int StealCount;
        public int StealChance;
        public byte ElemWeak;
        public byte ElemAbsorb;
        public byte ElemImmune;
        public byte ElemHalf;
        public int StealCommon;

        public bool Flying => (Traits & 1) != 0;
        public bool Armored => (Traits & 2) != 0;
        public bool Stealable => (Traits & 4) != 0;
        public bool Chest => (Traits & 8) != 0;
    }

    public struct AutoBattleCtb
    {
        public int Actor;
        public int Ticks;
    }

    public struct AutoBattleCommand
    {
        public int Id;
        public int ParentId;
        public byte WindowKind;
        public byte Flags;
        public int MpCost;
        public int ItemCount;
        public byte Power;
        public byte Formula;

        public bool Usable => (Flags & 1) != 0;
        public bool IsItem => (Flags & 2) != 0;
        public bool IsOverdrive => (Flags & 4) != 0;
        public bool IsDefend => (Flags & 8) != 0;
        public bool IsSteal => (Flags & 16) != 0;
        public bool IsMulti => (Flags & 32) != 0;
        public bool IsDamaging => (Flags & 64) != 0;
        public bool IsHeal => (Flags & 128) != 0;
    }

    public struct AutoBattleReserve
    {
        public int Index;
        public byte Flags;
        public int HpPct;

        public bool Dead => (Flags & 1) != 0;
        public bool Stone => (Flags & 2) != 0;
        public bool CanAct => (Flags & 4) != 0;
        public bool CanSteal => (Flags & 8) != 0;
        public bool CanMug => (Flags & 16) != 0;
    }

    /// <summary>
    /// Reusable parsed state of the native <c>FXAB</c> record for Lua Mod API 31 (<c>ffxu.autobattle</c>).
    /// Allocates nothing once constructed.
    /// </summary>
    public sealed class AutoBattleState
    {
        public const uint Magic = 0x42415846; // "FXAB"
        public const int Version = 1;
        public const int MinHeader = 28;
        public const int EnemyBytes = 14;
        public const int CtbBytes = 4;
        public const int CommandBytes = 12;
        public const int ReserveBytes = 4;

        public const int MaxEnemies = 8;
        public const int MaxCtb = 16;
        public const int MaxCommands = 256;
        public const int MaxReserve = 8;
        public const int NoActor = 0xff;
        public const int DefaultTarget = 0xff;

        public const int ModeFallback = 0;
        public const int ModeDefend = 1;
        public const int ModeCommand = 2;
        public const int ModeSwap = 3;

        public uint Update;
        public uint TurnSeq;
        public bool InBattle;
        public bool AutoBattle;
        public bool OverrideActive;
        public bool TurnReady;
        public bool CommandMissed;
        public bool InFlight;
        public bool SwapAllowed;
        /// <summary>Header byte 27: bit 0 an active member who can act now has Steal/Mug, bit 1 any active member has one.</summary>
        public int PartyThief;
        public bool PartyThiefCanAct => (PartyThief & 1) != 0;
        public bool PartyThiefKnows => (PartyThief & 2) != 0;
        /// <summary>False when nothing was fetched for this frame (or the record was cleared).</summary>
        public bool Fetched;
        public int Actor = NoActor;
        public int Depth = -1;
        public int WindowKind;
        public int ActorStr;
        public int ActorMag;

        public int EnemyCount;
        public int CtbCount;
        public int CommandCount;
        public int ReserveCount;

        public readonly AutoBattleEnemy[] Enemies = new AutoBattleEnemy[MaxEnemies];
        public readonly AutoBattleCtb[] Ctb = new AutoBattleCtb[MaxCtb];
        public readonly AutoBattleCommand[] Commands = new AutoBattleCommand[MaxCommands];
        public readonly AutoBattleReserve[] Reserve = new AutoBattleReserve[MaxReserve];

        public void Clear()
        {
            Update = 0;
            TurnSeq = 0;
            InBattle = false;
            AutoBattle = false;
            OverrideActive = false;
            TurnReady = false;
            CommandMissed = false;
            InFlight = false;
            SwapAllowed = false;
            PartyThief = 0;
            Fetched = false;
            Actor = NoActor;
            Depth = -1;
            WindowKind = 0;
            ActorStr = 0;
            ActorMag = 0;
            EnemyCount = 0;
            CtbCount = 0;
            CommandCount = 0;
            ReserveCount = 0;
        }

        public bool FindEnemy(int actorIndex, out AutoBattleEnemy enemy)
        {
            for (int i = 0; i < EnemyCount; i++)
            {
                if (Enemies[i].Index == actorIndex)
                {
                    enemy = Enemies[i];
                    return true;
                }
            }
            enemy = default;
            return false;
        }

        public bool Parse(byte[] bytes, int length)
        {
            if (bytes == null || length < MinHeader || length > bytes.Length)
            {
                Clear();
                return false;
            }
            uint magic = ReadU32(bytes, 0);
            ushort ver = ReadU16(bytes, 4);
            ushort hdr = ReadU16(bytes, 6);
            if (magic != Magic || ver != Version || hdr < MinHeader || hdr > length)
            {
                Clear();
                return false;
            }
            Update = ReadU32(bytes, 8);
            TurnSeq = ReadU32(bytes, 12);
            byte flags = bytes[16];
            InBattle = (flags & 1) != 0;
            AutoBattle = (flags & 2) != 0;
            OverrideActive = (flags & 4) != 0;
            TurnReady = (flags & 8) != 0;
            CommandMissed = (flags & 16) != 0;
            InFlight = (flags & 32) != 0;
            SwapAllowed = (flags & 64) != 0;
            Actor = bytes[17];
            Depth = (sbyte)bytes[18];
            WindowKind = bytes[19];
            int enemyCount = bytes[20];
            int ctbCount = bytes[21];
            int cmdCount = ReadU16(bytes, 22);
            int resCount = bytes[24];
            PartyThief = hdr >= 28 ? bytes[27] : 0;
            Fetched = true;
            ActorStr = bytes[25];
            ActorMag = bytes[26];

            int at = hdr;
            int need = enemyCount * EnemyBytes + ctbCount * CtbBytes + cmdCount * CommandBytes + resCount * ReserveBytes;
            if (at + need > length)
            {
                Clear();
                return false;
            }

            EnemyCount = Math.Min(enemyCount, MaxEnemies);
            for (int i = 0; i < enemyCount; i++)
            {
                if (i < EnemyCount)
                {
                    Enemies[i] = new AutoBattleEnemy
                    {
                        Index = bytes[at],
                        Traits = bytes[at + 1],
                        MonsterId = ReadU16(bytes, at + 2),
                        Evasion = bytes[at + 4],
                        StealCount = bytes[at + 5],
                        StealChance = bytes[at + 6],
                        ElemWeak = bytes[at + 7],
                        ElemAbsorb = bytes[at + 8],
                        ElemImmune = bytes[at + 9],
                        ElemHalf = bytes[at + 10],
                        StealCommon = ReadU16(bytes, at + 12),
                    };
                }
                at += EnemyBytes;
            }

            CtbCount = Math.Min(ctbCount, MaxCtb);
            for (int i = 0; i < ctbCount; i++)
            {
                if (i < CtbCount)
                {
                    Ctb[i] = new AutoBattleCtb
                    {
                        Actor = bytes[at],
                        Ticks = ReadU16(bytes, at + 2),
                    };
                }
                at += CtbBytes;
            }

            CommandCount = Math.Min(cmdCount, MaxCommands);
            for (int i = 0; i < cmdCount; i++)
            {
                if (i < CommandCount)
                {
                    Commands[i] = new AutoBattleCommand
                    {
                        Id = ReadU16(bytes, at),
                        ParentId = ReadU16(bytes, at + 2),
                        WindowKind = bytes[at + 4],
                        Flags = bytes[at + 5],
                        MpCost = ReadU16(bytes, at + 6),
                        ItemCount = ReadU16(bytes, at + 8),
                        Power = bytes[at + 10],
                        Formula = bytes[at + 11],
                    };
                }
                at += CommandBytes;
            }

            ReserveCount = Math.Min(resCount, MaxReserve);
            for (int i = 0; i < resCount; i++)
            {
                if (i < ReserveCount)
                {
                    Reserve[i] = new AutoBattleReserve
                    {
                        Index = bytes[at],
                        Flags = bytes[at + 1],
                        HpPct = bytes[at + 2],
                    };
                }
                at += ReserveBytes;
            }
            return true;
        }

        private static ushort ReadU16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        private static uint ReadU32(byte[] b, int o) =>
            (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
    }
}
