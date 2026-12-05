#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B48: Sensor and Scan (Libra) state (native/include/ffx_unity_battle.h, ffxu_battle_sensor).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sensor(IntPtr g, out NativeMethods.Buffer view);

        private bool _noBattleSensor;

        /// <summary>
        /// Copies the newest update's Sensor and Scan state ("FXSN") into <paramref name="buffer"/>, grown when needed.
        /// Returns its length, or 0 without a game (or with an older native library).
        /// </summary>
        public int BattleSensor(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noBattleSensor) return 0;
            try
            {
                return ffxu_battle_sensor(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noBattleSensor = true;
                return 0;
            }
        }
    }
}
