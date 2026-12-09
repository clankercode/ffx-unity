#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B193 (petrify-look): per-character HSV pass state (graphicEnableHSV /
    // graphicSetHSVParam) and Petrify (stone) status (BtlChr +0xdce / +0x606 bit 2
    // and g_EtChr +0x17 bit 0) (native/include/ffx_unity_actor_hsv.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_actor_hsv(IntPtr g, long update, out NativeMethods.Buffer result);

        private bool _noActorHsv;

        /// <summary>
        /// The active characters' HSV pass state and Petrify (stone) status for
        /// <paramref name="update"/> (negative: the newest), copied into
        /// <paramref name="buffer"/> (grown when too small): "AHSV", LE32 update,
        /// LE32 count, then per entry (20 bytes) LE16 slot, LE16 flags (1: HSV
        /// enabled, 2: battle stone, 4: VFX stone lock, 8: HSV valid) and four
        /// LE32 IEEE-754 floats (h, s, v, w). Returns the byte length; 0 when none
        /// is recorded or with an older native library that lacks this entry point.
        /// </summary>
        public int ActorHsvInto(long update, ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noActorHsv) return 0;
            try
            {
                return CopyInto(ffxu_actor_hsv(_game, update, out var b), b, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noActorHsv = true;
                return 0;
            }
        }
    }
}
