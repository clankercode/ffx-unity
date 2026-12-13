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

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_set_always_sensor(IntPtr g, int enabled);

        private bool _noBattleSensor;
        private bool _noAlwaysSensor;

        /// <summary>
        /// Enables or disables always-on Sensor in the native Sensor observer (display-only, nothing written to
        /// game memory). Safe before <see cref="Start"/> and live mid-battle.
        /// </summary>
        public void SetAlwaysSensor(bool enabled)
        {
            if (_noAlwaysSensor) return;
            try { ffxu_set_always_sensor(_game, enabled ? 1 : 0); }
            catch (EntryPointNotFoundException) { _noAlwaysSensor = true; }
        }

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
