#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B19 (room-animations): the frame each of the map's texture animations shows
    // (native/include/ffx_unity_texanim.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_texture_animations(IntPtr g, long update, out NativeMethods.Buffer result);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_char_texture_animations(IntPtr g, long update, out NativeMethods.Buffer result);

        /// <summary>
        /// The game's texture animations of more than one frame as of <paramref name="update"/> (the snapshot
        /// drawn; negative: the newest), copied into <paramref name="buffer"/> (grown when too small): "TXAN",
        /// the update it is of, a count, then per animation the frame shown, the frame count, a byte that is 1
        /// while it steps on its own timer, the name's length and the name. Returns the length; 0 when the room
        /// has none.
        /// </summary>
        public int TextureAnimationsInto(long update, ref byte[] buffer) =>
            CopyInto(ffxu_texture_animations(_game, update, out var b), b, ref buffer);

        private bool _noCharTexAnim;

        /// <summary>
        /// Lane B324: active per-character texture animation overlay layers as of <paramref name="update"/>
        /// ("CTXA", update, record count, then per active Mat_CTA target: slot, mesh, mat, flags, layer count,
        /// and 20-byte layer rects). Returns the byte length, or 0 when none are active.
        /// </summary>
        public int CharTextureAnimationsInto(long update, ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noCharTexAnim) return 0;
            try { return CopyInto(ffxu_char_texture_animations(_game, update, out var b), b, ref buffer); }
            catch (EntryPointNotFoundException) { _noCharTexAnim = true; return 0; }
        }
    }
}
