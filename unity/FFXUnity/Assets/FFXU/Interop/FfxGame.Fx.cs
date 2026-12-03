// FFXU (lane R1, fx-remaster): the native calls of native/include/ffx_unity_fx.h.
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_fx_hooks();
        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_fx_events(IntPtr g, out NativeMethods.Buffer result);
        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_fx_draw_owners(IntPtr g, long update, out NativeMethods.Buffer result);

        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_fx_owned_update();
        /// <summary>The newest update whose draw owners are stored, or -1.</summary>
        public long FxOwnedUpdate => ffxu_fx_owned_update();
        /// <summary>The effect hooks installed, as bits (15: all four, once the game has started).</summary>
        public uint FxHooks => ffxu_fx_hooks();
        /// <summary>The game's footstep and death events since the last call (48 bytes each); the length copied.</summary>
        public int FxEventsInto(ref byte[] buffer) => CopyInto(ffxu_fx_events(_game, out var b), b, ref buffer);
        /// <summary>The recreated effects' owners of an update's effect draws (a count, then a word per draw).</summary>
        public int FxDrawOwnersInto(uint update, ref byte[] buffer) => CopyInto(ffxu_fx_draw_owners(_game, update, out var b), b, ref buffer);
    }
}
