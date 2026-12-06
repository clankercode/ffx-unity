// FFXU (lane B68 atel-view, lane B73 atel-breaks): native Atel script disassembly, live worker
// sampling, story-progress / storage-0 watches, and opcode 0x40 instruction breakpoints
// (native/include/ffx_unity_atel.h).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        public const uint AtelStoryProgressStorage0Offset = 0x0a00u;

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_disasm(
            IntPtr g,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string? which,
            [Out] byte[]? buf,
            uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_workers(IntPtr g, out NativeMethods.Buffer result);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_watch_set(IntPtr g, uint storage0Offset, byte width, int targetValue);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_watch_clear(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_bp_set(IntPtr g, uint controller, uint codeOffset);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_bp_clear(IntPtr g, uint controller, uint codeOffset);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_bp_clear_all(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern ulong ffxu_atel_breaks_seq(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_breaks_state(IntPtr g, [Out] byte[]? buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_break_ack(IntPtr g, ulong hitSeq);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_block_checksum(IntPtr g, uint controller, out ulong outHash, out uint outLen);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_enable_atel_shadow();

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_atel_shadow_log(uint update, out NativeMethods.Buffer result);

        private static bool _noAtelShadow;

        /// <summary>Lane C2: records the game's Atel interpreter from the next boot on (before <see cref="Start"/>;
        /// <c>--shadow</c>). False when the loaded plug-in lacks it.</summary>
        public static bool EnableAtelShadow()
        {
            try { ffxu_enable_atel_shadow(); return true; }
            catch (EntryPointNotFoundException) { _noAtelShadow = true; return false; }
        }

        /// <summary>
        /// Lane C2: copies the Atel record of the update that ended at the boundary whose snapshot counts
        /// <paramref name="update"/> into <paramref name="buffer"/> (grown if needed; native/include/ffx_unity_atel.h).
        /// Returns the byte length, 0 when it is not kept, -1 when the plug-in has no record.
        /// </summary>
        public static int AtelShadowLogInto(uint update, ref byte[] buffer)
        {
            if (_noAtelShadow) return -1;
            try { return CopyInto(ffxu_atel_shadow_log(update, out var b), b, ref buffer); }
            catch (EntryPointNotFoundException) { _noAtelShadow = true; return -1; }
        }

        private bool _noAtelDisasm;
        private bool _noAtelWorkers;
        private bool _noAtelBreaks;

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

        /// <summary>
        /// Arms a write watch on storage-0 offset <paramref name="storage0Offset"/> (<see cref="AtelStoryProgressStorage0Offset"/>
        /// for story progress), width 1/2/4 bytes, optional <paramref name="targetValue"/> (&lt; 0 = any change).
        /// </summary>
        public bool AtelWatchSet(uint storage0Offset, byte width = 2, int targetValue = -1)
        {
            if (_game == IntPtr.Zero || _noAtelBreaks) return false;
            try
            {
                return ffxu_atel_watch_set(_game, storage0Offset, width, targetValue) == 1;
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelBreaks = true;
                return false;
            }
        }

        /// <summary>Disarms the active story-progress / storage-0 write watch.</summary>
        public bool AtelWatchClear()
        {
            if (_noAtelBreaks) return false;
            try
            {
                return ffxu_atel_watch_clear(_game) == 1;
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelBreaks = true;
                return false;
            }
        }

        /// <summary>Sets an opcode-0x40 instruction breakpoint at (<paramref name="controller"/>, <paramref name="codeOffset"/>).</summary>
        public bool AtelBreakpointSet(uint controller, uint codeOffset)
        {
            if (_game == IntPtr.Zero || _noAtelBreaks) return false;
            try
            {
                return ffxu_atel_bp_set(_game, controller, codeOffset) == 1;
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelBreaks = true;
                return false;
            }
        }

        /// <summary>Clears one instruction breakpoint and restores its original opcode byte.</summary>
        public bool AtelBreakpointClear(uint controller, uint codeOffset)
        {
            if (_game == IntPtr.Zero || _noAtelBreaks) return false;
            try
            {
                return ffxu_atel_bp_clear(_game, controller, codeOffset) == 1;
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelBreaks = true;
                return false;
            }
        }

        /// <summary>Clears all instruction breakpoints across all controllers and restores every written byte.</summary>
        public int AtelBreakpointsClearAll()
        {
            if (_game == IntPtr.Zero || _noAtelBreaks) return 0;
            try
            {
                return ffxu_atel_bp_clear_all(_game);
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelBreaks = true;
                return 0;
            }
        }

        /// <summary>Zero-allocation packed <c>(hit_seq &lt;&lt; 32) | generation</c> token for per-frame polling.</summary>
        public ulong AtelBreaksSeq()
        {
            if (_game == IntPtr.Zero || _noAtelBreaks) return 0UL;
            try
            {
                return ffxu_atel_breaks_seq(_game);
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelBreaks = true;
                return 0UL;
            }
        }

        /// <summary>Current watch config, active breakpoints, and pending hit as UTF-8 JSON.</summary>
        public string AtelBreaksState()
        {
            if (_noAtelBreaks) return "";
            try
            {
                return ReadText((b, n) => ffxu_atel_breaks_state(_game, b, n));
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelBreaks = true;
                return "";
            }
        }

        /// <summary>Dismisses the pending hit banner matching <paramref name="hitSeq"/>.</summary>
        public bool AtelBreakAck(ulong hitSeq)
        {
            if (_noAtelBreaks) return false;
            try
            {
                return ffxu_atel_break_ack(_game, hitSeq) == 1;
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelBreaks = true;
                return false;
            }
        }

        /// <summary>FNV-1a 64-bit checksum and byte length of <paramref name="controller"/>'s active script block in memory.</summary>
        public bool AtelBlockChecksum(uint controller, out ulong hash, out uint length)
        {
            hash = 0UL;
            length = 0u;
            if (_game == IntPtr.Zero || _noAtelBreaks) return false;
            try
            {
                return ffxu_atel_block_checksum(_game, controller, out hash, out length) == 1;
            }
            catch (EntryPointNotFoundException)
            {
                _noAtelBreaks = true;
                return false;
            }
        }
    }
}
