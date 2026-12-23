#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B603 (mp-battle-tap): the battle tap (native/include/ffx_unity_core.h, ffxu_battle_sync_*;
    // docs/multiplayer-battle-tap.md). It watches the battles this game plays and never changes them.
    public sealed partial class FfxGame
    {
        /// <summary>The save block's bytes in a tapped battle's start.</summary>
        public const int BattleSyncBlock = 0x68C0;

        /// <summary>A tapped battle's start: <c>ffxu_battle_start</c> (324 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct BattleSyncStart
        {
            public uint Battle, Update;
            /// <summary>The label: map &lt;&lt; 16 | formation.</summary>
            public uint Scene;
            /// <summary>-1 none forced, 1 the party, 2 the monsters.</summary>
            public int FirstStrike;
            public uint EncounterA, EncounterB, Rules, SeedDigest, BlockDigest, BlockLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 68)]
            public uint[] Brnd;
            public uint Rnd, Rnd2, RandFixed;
        }

        /// <summary>Where the tap stands: <c>ffxu_battle_sync_state</c> (28 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct BattleSyncState
        {
            public uint Armed, Running, Battle, Turn, Actor, Hash, Update;
        }

        /// <summary>One event of the tap: <c>ffxu_battle_event</c> (40 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct BattleSyncEvent
        {
            public const uint Start = 1, Turn = 2, Menu = 3, End = 4;
            public const uint Unknown = 0, Victory = 1, Escape = 2, Defeat = 3, Aborted = 4;

            public ulong Seq;
            public uint Kind, Battle, Update, TurnNumber;
            /// <summary>Start: scene, first strike (int), seed digest. Turn: actor, hash. Menu: actor.
            /// End: result, the game's end kind, 1 for a game over.</summary>
            public uint A, B, C;
            public uint Reserved;
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_arm(IntPtr g, int on, uint rules);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_start(IntPtr g, out BattleSyncStart start, [Out] byte[]? block, uint blockCap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_status(IntPtr g, out BattleSyncState state);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_events(IntPtr g, ulong after, [Out] BattleSyncEvent[] events, uint max, out ulong lost);

        private bool _noBattleSync;

        /// <summary>
        /// Taps every battle that starts from now on, under the protocol's Start rules byte, or stops doing so. False
        /// without a game, for rules the tap cannot hash (ParityV2 0x02, Pvp 0x20), or with an older native library.
        /// </summary>
        public bool ArmBattleSync(bool on, uint rules = 0)
        {
            if (_game == IntPtr.Zero || _noBattleSync) return false;
            try { return ffxu_battle_sync_arm(_game, on ? 1 : 0, rules) == 1; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return false; }
        }

        /// <summary>
        /// The newest tapped battle's start, and its save block when <paramref name="block"/> holds
        /// <see cref="BattleSyncBlock"/> bytes. False before the first. The block is a player's save: never log it.
        /// </summary>
        public bool TryBattleSyncStart(out BattleSyncStart start, byte[]? block = null)
        {
            start = default;
            if (_game == IntPtr.Zero || _noBattleSync) return false;
            try { return ffxu_battle_sync_start(_game, out start, block, (uint)(block?.Length ?? 0)) == 1; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return false; }
        }

        /// <summary>Whether the tap is armed and a tapped battle runs, and that battle's newest accepted turn.</summary>
        public BattleSyncState BattleSync()
        {
            if (_game == IntPtr.Zero || _noBattleSync) return default;
            try { return ffxu_battle_sync_status(_game, out BattleSyncState state) == 1 ? state : default; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return default; }
        }

        /// <summary>
        /// Copies the tap's events after <paramref name="after"/> (a <c>Seq</c>, 0 for all) into the caller's buffer,
        /// oldest first; <paramref name="lost"/> counts those the native ring no longer has. Returns how many.
        /// </summary>
        public int ReadBattleSyncEvents(ulong after, BattleSyncEvent[] buffer, out ulong lost)
        {
            lost = 0;
            if (_game == IntPtr.Zero || _noBattleSync || buffer == null || buffer.Length == 0) return 0;
            try { return Math.Max(0, ffxu_battle_sync_events(_game, after, buffer, (uint)buffer.Length, out lost)); }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return 0; }
        }
    }
}
