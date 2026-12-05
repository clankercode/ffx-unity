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

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_camera_pick(IntPtr g, int shot);

        private bool _noBattleCameras;

        /// <summary>
        /// Copies the newest frame boundary's battle cameras ("FXBC", 80 bytes and 24 a shot; 464 always suffice) into
        /// <paramref name="buffer"/>. Returns the length, or 0 without a game, with a native library from before this
        /// call existed, or when the buffer is too small. Nothing is asked of the game: the native side reads only
        /// while this is called, and gives a pick back to the game when nobody has for four seconds.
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

        /// <summary>
        /// Asks for shot <paramref name="shot"/> of the battle's list (0-based), or with a negative one for the game's
        /// own camera (auto). The game thread applies it at its next frame boundary while the state is being read; a
        /// new battle, a party swap, a battle's end and a reader that stops reading give the camera back to the game.
        /// False without a game.
        /// </summary>
        public bool BattleCameraPick(int shot)
        {
            if (_game == IntPtr.Zero || _noBattleCameras) return false;
            try
            {
                return ffxu_battle_camera_pick(_game, shot) != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noBattleCameras = true;
                return false;
            }
        }
    }
}
