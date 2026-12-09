#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B28: the Overdrive mini-game's window (native/include/ffx_unity_battle.h, ffxu_battle_overdrive).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_overdrive(IntPtr g, byte[] buffer, uint cap);

        private bool _noOverdrive;

        /// <summary>
        /// Copies the newest update's Overdrive window ("FXOD" v3, 208 bytes) into <paramref name="buffer"/> (at least
        /// 208 bytes). Returns its length, 0 without one (also with a native library from before this call existed).
        /// </summary>
        public int BattleOverdrive(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noOverdrive || buffer == null || buffer.Length < 208) return 0;
            try
            {
                return Math.Max(0, ffxu_battle_overdrive(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noOverdrive = true;
                return 0;
            }
        }
    }
}
