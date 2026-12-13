#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B289 (arena-ui): Monster Arena / sa_menu state (slot 0xb, ffxu_arena_state) and
    // shared capture-count reader (ffxu_arena_captures, shared with lane B291 capture-helper).
    // Header: native/include/ffx_unity_arena.h.
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_arena_captures(IntPtr g, [Out] byte[] buffer, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_arena_state(IntPtr g, out NativeMethods.Buffer state);

#if !FFXU_RELEASE || UNITY_EDITOR
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_arena_seed_for_self_check(IntPtr g, int unlocked);
#endif

        private bool _noArenaCaptures;
        private bool _noArenaState;
#if !FFXU_RELEASE || UNITY_EDITOR
        private bool _noArenaSeed;
#endif

        /// <summary>Fixed byte size of the <c>"FXAC"</c> v1 capture table (16 + 139 * 12 = 1684).</summary>
        public const int ArenaCapturesBytes = 1684;

        /// <summary>
        /// Copies the save's Monster Arena capture table (<c>"FXAC"</c> v1, <see cref="ArenaCapturesBytes"/> bytes)
        /// into <paramref name="buffer"/>. Returns the byte count written, or 0 without a game, without a valid save,
        /// with a short buffer, or on an older native library.
        /// </summary>
        public int ArenaCaptures(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noArenaCaptures || buffer == null || buffer.Length < ArenaCapturesBytes) return 0;
            try
            {
                return Math.Max(0, ffxu_arena_captures(_game, buffer, (uint)buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noArenaCaptures = true;
                return 0;
            }
        }

        /// <summary>
        /// Copies the newest update's <c>sa_menu</c> / Monster Arena screen state (<c>"FXAR"</c> v1) into
        /// <paramref name="buffer"/>, grown when needed. Returns its length while slot <c>0xb</c> is open, or 0
        /// without a game, while shut, or on an older native library.
        /// </summary>
        public int ArenaState(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noArenaState) return 0;
            try
            {
                return ffxu_arena_state(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noArenaState = true;
                return 0;
            }
        }

        /// <summary>
        /// Self-checks only (<c>--selftest-arena</c>, development builds only): queues seeding Monster Arena unlock
        /// flags and sample captures on a developer save. Compiled out in release builds and refused by native outside
        /// <c>--selftest-arena</c>.
        /// </summary>
        public bool SelfCheckSeedArena(bool unlocked)
        {
#if FFXU_RELEASE && !UNITY_EDITOR
            _ = unlocked;
            return false;
#else
            if (_game == IntPtr.Zero || _noArenaSeed) return false;
            try
            {
                return ffxu_arena_seed_for_self_check(_game, unlocked ? 1 : 0) != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noArenaSeed = true;
                return false;
            }
#endif
        }
    }
}
