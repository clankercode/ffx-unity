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

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_fiend_moves(IntPtr g, uint actor, [Out] uint[] moves, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_begin(IntPtr g, uint label, int firstStrike);

        /// <summary>How many a monster's move hits: <c>FFXU_FIEND_SCOPE_*</c>.</summary>
        public enum BattleFiendScope { One = 0, Group = 1, Side = 2, Self = 3, None = 4 }

        /// <summary>One move of a monster: <c>ffxu_fiend_move</c>.</summary>
        public sealed class BattleFiendMove
        {
            public int Id, Mp;
            public bool Usable;
            public BattleFiendScope Scope;
            /// <summary>The choices: for each, a bit for every slot the move would hit.</summary>
            public uint[] Targets = Array.Empty<uint>();
        }

        /// <summary>The most moves a monster has, and one's size in words.</summary>
        private const int FiendMoves = 16, FiendMoveWords = 5 + BattleSyncSeats;

        /// <summary>What the monster in slot <paramref name="actor"/> can do now, or null when no such monster fights.</summary>
        public BattleFiendMove[]? ReadBattleFiend(int actor)
        {
            if (_game == IntPtr.Zero || _noBattleShare || actor < 0) return null;
            var words = new uint[FiendMoves * FiendMoveWords];
            int n;
            try { n = ffxu_battle_sync_fiend_moves(_game, (uint)actor, words, FiendMoves); }
            catch (EntryPointNotFoundException) { _noBattleShare = true; return null; }
            if (n < 0) return null;
            var all = new BattleFiendMove[Math.Min(n, FiendMoves)];
            for (int k = 0; k < all.Length; k++)
            {
                int at = k * FiendMoveWords;
                var targets = new uint[Math.Min(words[at + 4], BattleSyncSeats)];
                Array.Copy(words, at + 5, targets, 0, targets.Length);
                all[k] = new BattleFiendMove { Id = (int)words[at], Mp = (int)words[at + 1], Usable = words[at + 2] != 0, Scope = (BattleFiendScope)words[at + 3], Targets = targets };
            }
            return all;
        }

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

        /// <summary>
        /// Begins a battle of this game's own by its label (map &lt;&lt; 16 | formation) at the next frame boundary, on the
        /// player's own save: the party (1) or the monsters (2) strike first, or as the game rolls it (-1). It is held as any
        /// other of this game's own (<see cref="HoldBattleSync"/>). Refused while the tap is disarmed, for a label the game's
        /// tables do not have, and while the player is not free to act; looked at again at the boundary, and a Refused event
        /// tells what came in between.
        /// </summary>
        public BattleSyncRefusal BeginBattleSync(uint label, int firstStrike)
        {
            if (_game == IntPtr.Zero || _noBattleShare) return BattleSyncRefusal.NoGame;
            try { return (BattleSyncRefusal)ffxu_battle_sync_begin(_game, label, firstStrike); }
            catch (EntryPointNotFoundException) { _noBattleShare = true; return BattleSyncRefusal.NoGame; }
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
