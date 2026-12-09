#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B181 (battle-visuals-2): characters drawn through the game's VFX pass
    // (Ps2Lighting / DrawCharacter) or faded via graphicCharacterInstanceSetMeshAlpha
    // (native/include/ffx_unity_vfx_actors.h).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_vfx_actor_draws(IntPtr g, long update, out NativeMethods.Buffer result);

        private bool _noVfxActorDraws;

        /// <summary>
        /// The characters recorded as VFX-drawn or mesh-alpha-faded for <paramref name="update"/>
        /// (negative: the newest), copied into <paramref name="buffer"/> (grown when too small):
        /// "VFXA", LE32 update, LE32 count, then per entry LE16 slot, LE16 flags (1: VFX-drawn,
        /// 2: has mesh alpha) and LE32 float alpha. Returns the byte length; 0 when none is recorded
        /// or with an older native library that lacks this entry point.
        /// </summary>
        public int VfxActorDrawsInto(long update, ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noVfxActorDraws) return 0;
            try
            {
                return CopyInto(ffxu_vfx_actor_draws(_game, update, out var b), b, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noVfxActorDraws = true;
                return 0;
            }
        }
    }
}
