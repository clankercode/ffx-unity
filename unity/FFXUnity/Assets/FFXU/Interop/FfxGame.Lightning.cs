#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B248 (thunder-plains): the Thunder Plains' lightning dodge counters (native/include/ffx_unity_core.h,
    // ffxu_lightning_record).
    public sealed partial class FfxGame
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct LightningRecord
        {
            /// <summary>1 with a game running and its variables read.</summary>
            public uint Known;
            public int Strikes, Dodged, Best, Streak;
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_lightning_record(IntPtr g, out LightningRecord record);

        private bool _noLightning;

        /// <summary>
        /// The counters as the game's own event scripts keep them: every bolt, every bolt dodged, the longest run and
        /// the run in progress. <c>Known</c> is 0 without a game or with a native library from before this call existed.
        /// </summary>
        public LightningRecord Lightning()
        {
            if (_game == IntPtr.Zero || _noLightning) return default;
            try
            {
                return ffxu_lightning_record(_game, out LightningRecord record) != 0 ? record : default;
            }
            catch (EntryPointNotFoundException)
            {
                _noLightning = true;
                return default;
            }
        }
    }
}
