#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B270 (ronso-hint): Kimahri's Ronso Rage state and per-enemy Lancet learn commands
    // (native/include/ffx_unity_core.h, ffxu_ronso_record).
    public sealed partial class FfxGame
    {
        public const int MaxRonsoRages = 32;
        public const int MaxRonsoEnemies = 11;

        [StructLayout(LayoutKind.Sequential)]
        public struct RonsoRecord
        {
            /// <summary>1 when the game's kernel/save tables were read.</summary>
            public uint Valid;
            /// <summary>1 when Kimahri is a party member (active or reserve: MsGetSavePlyJoin(3) != 0).</summary>
            public uint Joined;
            /// <summary>1 when Kimahri is active on the battlefield now (actor 3 +0xdc8 != 0).</summary>
            public uint InBattle;
            /// <summary>Number of learnt Ronso Rage command IDs written into the rages buffer.</summary>
            public uint RageCount;
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_ronso_record(
            IntPtr g,
            out RonsoRecord header,
            [Out] ushort[]? rages,
            uint ragesCap,
            [Out] ushort[]? enemyRages,
            uint enemiesCap);

        private bool _noRonso;

        /// <summary>
        /// Reads Kimahri's party/battle status, learnt Ronso Rages (into <paramref name="rages"/>, up to
        /// <see cref="MaxRonsoRages"/>), and each active enemy's Lancet command (into <paramref name="enemyRages"/>,
        /// indexed by <c>actorIndex - 20</c>, 0 when absent or teaches none). Returns false without a game, before
        /// kernel tables load, or with an older native library. Zero GC allocations when caller reuses the buffers.
        /// </summary>
        public bool Ronso(out RonsoRecord record, ushort[]? rages, ushort[]? enemyRages)
        {
            record = default;
            if (_game == IntPtr.Zero || _noRonso) return false;
            try
            {
                uint rCap = rages != null ? (uint)rages.Length : 0u;
                uint eCap = enemyRages != null ? (uint)enemyRages.Length : 0u;
                return ffxu_ronso_record(_game, out record, rages, rCap, enemyRages, eCap) != 0 && record.Valid != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noRonso = true;
                return false;
            }
        }
    }
}
