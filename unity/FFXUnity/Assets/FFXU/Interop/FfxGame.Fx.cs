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
        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_fx_set_cull_bypass(int on);
        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern ulong ffxu_fx_cull_bypassed();
        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern void ffxu_fx_set_own_camera(int valid, float[]? viewMatrix16);
        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern ulong ffxu_fx_own_camera_applied();
        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_fx_fp_entries(IntPtr g, long update, out NativeMethods.Buffer result);
        [DllImport("ffx_unity_core", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_fx_rwtt(IntPtr g, out NativeMethods.Buffer result);

        private bool _noFxCullBypass;
        private bool _noFxOwnCamera;
        private bool _noFxFpEntries;
        private bool _noFxRwtt;

        /// <summary>The newest update whose draw owners are stored, or -1.</summary>
        public long FxOwnedUpdate => ffxu_fx_owned_update();
        /// <summary>The effect hooks installed, as bits (15: all four, once the game has started).</summary>
        public uint FxHooks => ffxu_fx_hooks();
        /// <summary>The game's footstep and death events since the last call (48 bytes each); the length copied.</summary>
        public int FxEventsInto(ref byte[] buffer) => CopyInto(ffxu_fx_events(_game, out var b), b, ref buffer);
        /// <summary>The recreated effects' owners of an update's effect draws (a count, then a word per draw).</summary>
        public int FxDrawOwnersInto(uint update, ref byte[] buffer) => CopyInto(ffxu_fx_draw_owners(_game, update, out var b), b, ref buffer);

        /// <summary>
        /// Lane B110: bypasses the game's field-effect camera-frustum cull (<c>pppCheckViewCylinder</c>) while an FFXU
        /// camera mode is drawing, or restores the game's exact visibility test in Game camera mode.
        /// </summary>
        public void SetFxCullBypass(bool on)
        {
            if (_noFxCullBypass) return;
            try
            {
                ffxu_fx_set_cull_bypass(on ? 1 : 0);
            }
            catch (EntryPointNotFoundException)
            {
                _noFxCullBypass = true;
            }
        }

        /// <summary>Lane B110: how many <c>pppCheckViewCylinder</c> checks were bypassed since boot (diagnostics).</summary>
        public ulong FxCullBypassed
        {
            get
            {
                if (_noFxCullBypass) return 0;
                try
                {
                    return ffxu_fx_cull_bypassed();
                }
                catch (EntryPointNotFoundException)
                {
                    _noFxCullBypass = true;
                    return 0;
                }
            }
        }

        /// <summary>
        /// Lane B393 (desert-sand): supplies FFXU's drawn camera view matrix (16 floats, FFX field space) to
        /// <c>pppFpLoop</c> while an FFXU camera mode is drawing, or clears it (<paramref name="valid"/> false) in Game
        /// camera mode so camera-attached VFX and <c>drawMdl</c> winding tests match the drawn camera.
        /// </summary>
        public void SetOwnVfxCamera(bool valid, float[]? viewMatrix16)
        {
            if (_noFxOwnCamera) return;
            try
            {
                ffxu_fx_set_own_camera(valid && viewMatrix16 != null && viewMatrix16.Length >= 16 ? 1 : 0,
                    valid ? viewMatrix16 : null);
            }
            catch (EntryPointNotFoundException)
            {
                _noFxOwnCamera = true;
            }
        }

        /// <summary>Lane B393: how many <c>pppFpLoop</c> camera copies used FFXU's drawn camera since boot (diagnostics).</summary>
        public ulong FxOwnCameraApplied
        {
            get
            {
                if (_noFxOwnCamera) return 0;
                try
                {
                    return ffxu_fx_own_camera_applied();
                }
                catch (EntryPointNotFoundException)
                {
                    _noFxOwnCamera = true;
                    return 0;
                }
            }
        }

        /// <summary>Whether the plug-in reads the live field-program table (false once an older plug-in lacks it).</summary>
        public bool HasFxFpEntries => !_noFxFpEntries;

        /// <summary>
        /// Lane B110: reads the active map's live field-program table (<c>g_FpData</c>) at <paramref name="update"/>
        /// (or newest stored update when &lt; 0): LE32 count followed by 32-byte records.
        /// </summary>
        public int FxFpEntriesInto(long update, ref byte[] buffer)
        {
            if (_noFxFpEntries) return 0;
            try
            {
                return CopyInto(ffxu_fx_fp_entries(_game, update, out var b), b, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noFxFpEntries = true;
                return 0;
            }
        }

        /// <summary>
        /// Lane B354: reads the active Render World To Texture (<c>"RWTT"</c>) orthographic camera state
        /// (<c>g_PhyreScene + 0xfc00</c>): 96-byte <c>"RWTT"</c> record.
        /// </summary>
        public int FxRwttInto(ref byte[] buffer)
        {
            if (_noFxRwtt) return 0;
            try
            {
                return CopyInto(ffxu_fx_rwtt(_game, out var b), b, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noFxRwtt = true;
                return 0;
            }
        }
    }
}
