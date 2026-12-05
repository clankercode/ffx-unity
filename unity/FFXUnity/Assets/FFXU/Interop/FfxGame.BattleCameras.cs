#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B52 (battle-cameras): the battle's idle cameras (native/include/ffx_unity_battle_cameras.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_cameras(IntPtr g, byte[] buffer, uint cap);

        private bool _noBattleCameras;

        /// <summary>
        /// Copies the newest frame boundary's battle cameras ("FXBC", 80 bytes and 24 a shot; 464 always suffice) into
        /// <paramref name="buffer"/>. Returns the length, or 0 without a game, with a native library from before this
        /// call existed, or when the buffer is too small. Nothing is asked of the game: the native side reads only
        /// while this is called.
        /// </summary>
        public int BattleCameras(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noBattleCameras) return 0;
            try
            {
                return Math.Max(0, ffxu_battle_cameras(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noBattleCameras = true;
                return 0;
            }
        }
    }
}
