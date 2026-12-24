#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B611 (mp-battle-api): what mod API 61 needs beside the battle tap and drive (FfxGame.BattleSync.cs).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_enforce(IntPtr g, int on);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_battle_sync_data_hash(IntPtr g);

        private bool _noBattleShare;

        /// <summary>
        /// Whether this game keeps the rules of a shared battle from now on, while one is asked for or runs: ×1 whatever
        /// speed was asked for, no pause, no Supercharge. What the player had comes back afterwards. False with an older
        /// native library.
        /// </summary>
        public bool EnforceBattleSync(bool on)
        {
            if (_game == IntPtr.Zero || _noBattleShare) return false;
            try { return ffxu_battle_sync_enforce(_game, on ? 1 : 0) == 1; }
            catch (EntryPointNotFoundException) { _noBattleShare = true; return false; }
        }

        /// <summary>A digest of the commands, items, monster moves and auto-abilities the game has in memory, the same in
        /// every language; 0 before it has read them.</summary>
        public uint BattleDataHash()
        {
            if (_game == IntPtr.Zero || _noBattleShare) return 0;
            try { return ffxu_battle_sync_data_hash(_game); }
            catch (EntryPointNotFoundException) { _noBattleShare = true; return 0; }
        }
    }
}
