#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane mp-duel-engine: a duel in the game's engine, three of the party against three (native/include/ffx_unity_core.h,
    // ffxu_battle_sync_drive_duel and what follows it; docs/multiplayer-duel-engine.md). An older native library has none of
    // it: every call says so once by its answer, and is not tried again.
    public sealed partial class FfxGame
    {
        /// <summary>A side of a duel, its items, its shared commands and an ability record, in bytes.</summary>
        public const int DuelTeamSize = 3, DuelBagBytes = 0x150, DuelSharedBytes = 0x20, DuelAbilityBytes = 0x1C, DuelCharacters = 7;
        /// <summary>Nobody in a place of a team.</summary>
        public const byte DuelNobody = 0xFF;
        /// <summary><c>FFXU_DUEL_AUTO_LIFE</c>: who comes back by Auto-Life is not out. Both games of a duel need the same.</summary>
        public const byte DuelAutoLife = 1;

        /// <summary>What a duel is beyond its start: <c>ffxu_battle_duel</c> (572 bytes, no padding).</summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BattleDuel
        {
            /// <summary>One to three characters (0 to 6) a side, <see cref="DuelNobody"/> past them.</summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = DuelTeamSize)]
            public byte[] TeamA;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = DuelTeamSize)]
            public byte[] TeamB;
            /// <summary>The characters whose record in <see cref="Abilities"/> counts, a bit each.</summary>
            public byte Given;
            /// <summary>0 or <see cref="DuelAutoLife"/>.</summary>
            public byte Flags;
            /// <summary>Team B's own of what a save has once: the commands all its characters share, and its items.</summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = DuelSharedBytes)]
            public byte[] SharedB;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = DuelBagBytes)]
            public byte[] BagB;
            /// <summary><see cref="DuelCharacters"/> ability records of <see cref="DuelAbilityBytes"/>, one behind the other.</summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = DuelCharacters * DuelAbilityBytes)]
            public byte[] Abilities;

            /// <summary>Whether every array is there with its length: the marshaller refuses another by an exception.</summary>
            internal bool Whole => Is(TeamA, DuelTeamSize) && Is(TeamB, DuelTeamSize) && Is(SharedB, DuelSharedBytes) && Is(BagB, DuelBagBytes)
                && Is(Abilities, DuelCharacters * DuelAbilityBytes);
            private static bool Is(byte[] part, int length) => part != null && part.Length == length;
        }

        /// <summary>Where a duel's battle stands.</summary>
        public enum DuelStage : uint
        {
            /// <summary>There was none yet, or it was accepted and has not started.</summary>
            None = 0,
            Loading = 1,
            /// <summary>Its six are in place.</summary>
            Fighting = 2,
            Over = 3,
        }

        /// <summary><c>ffxu_battle_duel_state</c> (16 bytes).</summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BattleDuelStatus
        {
            public DuelStage Stage;
            /// <summary><c>FFXU_DUEL_*</c>, the protocol's numbers: 0 none, 1 A wins, 2 B wins, 3 a draw, 4 A forfeits, 5 B forfeits.</summary>
            public uint Result;
            /// <summary>The team that left: 0 A, 1 B, 3 none.</summary>
            public uint Forfeit;
            /// <summary>The stage's monsters, a bit for each slot: never shown and never in the battle.</summary>
            public uint Hidden;
        }

        /// <summary>Who is out of a duel (<see cref="ForfeitDuel"/>).</summary>
        public enum DuelLeaver : uint { TeamA = 0, TeamB = 1, CalledOff = 2 }

        /// <summary>The bytes of <see cref="ReadDuelFacts"/>'s tables, and where each part is.</summary>
        public const int DuelTablesBytes = 3272, DuelGearAt = 1024, DuelSumsAt = 3072, DuelTablesThereAt = 3268;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_drive_duel(IntPtr g, in BattleSyncStart start, in BattleDuel duel, [In] byte[] block, uint blockLen,
            uint keep);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_duel(IntPtr g, out BattleDuelStatus state);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_duel_forfeit(IntPtr g, uint who);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_duel_facts(IntPtr g, [Out] byte[] save, uint saveLen, [Out] byte[] tables, uint tablesLen);

        private bool _noBattleDuel;

        /// <summary>The sides of this game's duel, the last one's after it, null before the first.</summary>
        public BattleDuelState? DuelState { get; set; }

        /// <summary>
        /// Starts the duel at the next frame boundary, as <see cref="DriveBattle"/> starts another game's battle: on both
        /// duelists' games, with the save borrowed first, then held at the load barrier. <paramref name="block"/> has both teams
        /// in it (<c>PvpApply.Field</c>), so the names are the block's: <paramref name="keepConfig"/> keeps the player's own
        /// settings and nothing else. <see cref="BattleSyncRefusal.Rules"/> with a native library that plays no duels.
        /// </summary>
        public BattleSyncRefusal DriveDuel(in BattleSyncStart start, in BattleDuel duel, byte[]? block, bool keepConfig = true)
        {
            if (_game == IntPtr.Zero || _noBattleSync) return BattleSyncRefusal.NoGame;
            if (_noBattleDuel) return BattleSyncRefusal.Rules;
            if (start.Brnd == null || start.Brnd.Length != 68 || !duel.Whole || block == null) return BattleSyncRefusal.BadStart;
            try
            {
                return (BattleSyncRefusal)ffxu_battle_sync_drive_duel(_game, in start, in duel, block, (uint)block.Length,
                    (uint)(keepConfig ? BattleSyncKeep.Config : BattleSyncKeep.None));
            }
            catch (EntryPointNotFoundException) { _noBattleDuel = true; return BattleSyncRefusal.Rules; }
        }

        /// <summary>Where the running duel stands, else the last one; nothing from an accepted <see cref="DriveDuel"/> until its
        /// battle starts. False without a game or with an older native library.</summary>
        public bool TryDuel(out BattleDuelStatus state)
        {
            state = default;
            if (_game == IntPtr.Zero || _noBattleDuel) return false;
            try { return ffxu_battle_sync_duel(_game, out state) == 1; }
            catch (EntryPointNotFoundException) { _noBattleDuel = true; return false; }
        }

        /// <summary>Ends the duel at the game's next look, from an accepted <see cref="DriveDuel"/> on. False without one, or when
        /// it is given up or decided already: the first word counts.</summary>
        public bool ForfeitDuel(DuelLeaver who)
        {
            if (_game == IntPtr.Zero || _noBattleDuel) return false;
            try { return ffxu_battle_sync_duel_forfeit(_game, (uint)who) == 1; }
            catch (EntryPointNotFoundException) { _noBattleDuel = true; return false; }
        }

        /// <summary>
        /// What a player's team is made of: the live save block (<see cref="BattleSyncBlock"/> bytes: a player's save, never log
        /// it) and the game's tables (<see cref="DuelTablesBytes"/> bytes, <c>PvpFacts</c> reads them). False without a game,
        /// for other lengths or with an older native library.
        /// </summary>
        public bool ReadDuelFacts(byte[]? save, byte[]? tables)
        {
            if (_game == IntPtr.Zero || _noBattleDuel || save?.Length != BattleSyncBlock || tables?.Length != DuelTablesBytes) return false;
            try { return ffxu_battle_sync_duel_facts(_game, save, (uint)save.Length, tables, (uint)tables.Length) == 1; }
            catch (EntryPointNotFoundException) { _noBattleDuel = true; return false; }
        }
    }
}
