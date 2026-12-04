#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B22 (baaj-models): the parts (models) of each character the game hides
    // (native/include/ffx_unity_parts.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_hidden_parts(IntPtr g, long update, out NativeMethods.Buffer result);

        private bool _noHiddenParts;

        /// <summary>
        /// The characters with a hidden part as of <paramref name="update"/> (the snapshot drawn; negative: the
        /// newest), copied into <paramref name="buffer"/> (grown when too small): "PRTH", the update it is of, a count,
        /// then per character its slot (LE16), its model count (a byte), a pad byte and its hidden models as an LE64
        /// mask. Returns the length; 0 when nothing is hidden, or with a plug-in that has no such call.
        /// </summary>
        public int HiddenPartsInto(long update, ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noHiddenParts) return 0;
            try
            {
                return CopyInto(ffxu_hidden_parts(_game, update, out var b), b, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noHiddenParts = true;
                return 0;
            }
        }
    }
}
