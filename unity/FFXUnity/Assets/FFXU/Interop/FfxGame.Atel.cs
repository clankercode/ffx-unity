// FFXU (lane B68, atel-view): native Atel script disassembly and live worker sampling
// (native/include/ffx_unity_atel.h).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_disasm(
            IntPtr g,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string? which,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_workers(IntPtr g, out NativeMethods.Buffer result);

        private bool _noAtelDisasm;
        private bool _noAtelWorkers;

        /// <summary>
        /// Annotated disassembly of the current running script (when <paramref name="which"/> is null or empty)
        /// or a named map/monster/controller script, as UTF-8 JSON. Cached natively per script and dropped on
        /// room changes. Returns empty string if the loaded plug-in lacks this export.
        /// </summary>
        public string AtelDisasm(string? which = null)
        {
            if (_noAtelDisasm) return "";
            try
            {
                return ReadText((b, n) => ffxu_atel_disasm(_game, which, b, n));
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelDisasm = true;
                return "";
            }
        }

        /// <summary>
        /// Copies live Atel worker state across active controllers into <paramref name="buffer"/> (grown if
        /// needed) in the `"ATLW"` binary format (`native/include/ffx_unity_atel.h`). Returns the byte length
        /// copied, or 0 when unavailable. Zero allocation per frame once <paramref name="buffer"/> is sized.
        /// </summary>
        public int AtelWorkersInto(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noAtelWorkers) return 0;
            try
            {
                return CopyInto(ffxu_atel_workers(_game, out var b), b, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelWorkers = true;
                return 0;
            }
        }
    }
}
