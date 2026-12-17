#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B23 (screen-passes): the game's full-screen passes (native/include/ffx_unity_screen.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_dream_filter(IntPtr g, long update, out NativeMethods.Buffer result);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_shatter(IntPtr g, long update, out NativeMethods.Buffer result);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_entry(IntPtr g, long update, out NativeMethods.Buffer result);

        private bool _noDreamFilter, _noBattleShatter, _noBattleEntry;

        /// <summary>
        /// The flashback filter's quads as the game drew them in <paramref name="update"/> (the snapshot drawn;
        /// negative: the newest), copied into <paramref name="buffer"/> (grown when too small): "DRMF", the update it
        /// is of, the dream state, then the quads. Returns the length; 0 before the first update, or with a plug-in
        /// older than the call.
        /// </summary>
        public int DreamFilterInto(long update, ref byte[] buffer)
        {
            if (_noDreamFilter) return 0;
            try { return CopyInto(ffxu_dream_filter(_game, update, out var b), b, ref buffer); }
            catch (EntryPointNotFoundException) { _noDreamFilter = true; return 0; }
        }

        /// <summary>
        /// The battle-entry transition as the game drew it in <paramref name="update"/> (negative: the newest), copied
        /// into <paramref name="buffer"/>: "BRKS", the update it is of, the renders and captures, the flags and
        /// opacity, then each piece's two halves. Returns the length; 0 before the first update, or with an older
        /// plug-in.
        /// </summary>
        public int BattleShatterInto(long update, ref byte[] buffer)
        {
            if (_noBattleShatter) return 0;
            try { return CopyInto(ffxu_battle_shatter(_game, update, out var b), b, ref buffer); }
            catch (EntryPointNotFoundException) { _noBattleShatter = true; return 0; }
        }

        /// <summary>
        /// The story battles' entry effect (the swirl) as the game drew it in <paramref name="update"/> (negative: the
        /// newest), copied into <paramref name="buffer"/>: "BENL", the update it is of, the entry part that started, the
        /// draws, the hold flag, the lines' colour and depths, the read hold and the HD blur's state, then each line's
        /// place and fade. Returns the length; 0 before the first update, or with a plug-in older than the call.
        /// </summary>
        public int BattleEntryInto(long update, ref byte[] buffer)
        {
            if (_noBattleEntry) return 0;
            try { return CopyInto(ffxu_battle_entry(_game, update, out var b), b, ref buffer); }
            catch (EntryPointNotFoundException) { _noBattleEntry = true; return 0; }
        }
    }
}
