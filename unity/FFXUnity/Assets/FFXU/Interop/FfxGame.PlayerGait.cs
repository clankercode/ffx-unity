#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B599 (mp-field-read): the player character's own motion speed (native/include/ffx_unity_player_gait.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_player_gait(IntPtr g, out float gait);

        private bool _noPlayerGait;

        /// <summary>
        /// The player character's motion speed as the game keeps it: 0 standing, about 37.7 at a full run. -1 without a
        /// player character, without a game, or with a native library from before this call existed.
        /// </summary>
        public float PlayerGait()
        {
            if (_game == IntPtr.Zero || _noPlayerGait) return -1;
            try
            {
                return ffxu_player_gait(_game, out float gait) != 0 ? gait : -1;
            }
            catch (EntryPointNotFoundException)
            {
                _noPlayerGait = true;
                return -1;
            }
        }
    }
}
