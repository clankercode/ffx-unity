#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B516 (magic-urn-helper): the Magic Urn battles' shared pick and outcome (native/include/ffx_unity_core.h,
    // ffxu_magic_urn_record). Read-only; the pick marks the guaranteed-Wrong! urn at slot 20 + pick.
    public sealed partial class FfxGame
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct MagicUrnRecord
        {
            /// <summary>1 in an urn battle (nagi05_06 or nagi05_50) with its shared storage read.</summary>
            public uint Known;
            /// <summary>The battle's scene (field &lt;&lt; 16 | formation).</summary>
            public uint Scene;
            /// <summary>0..4: the trap index; trap slot = 20 + pick.</summary>
            public int Pick;
            /// <summary>100 at rest, 0..7 Bingo! prize, 8 Wrong!.</summary>
            public int Outcome;
            /// <summary>Bits 0..4: urn slot 20+k already hit this battle (a second hit is always Wrong!).</summary>
            public uint HitMask;
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_magic_urn_record(IntPtr g, out MagicUrnRecord record);

        private bool _noMagicUrn;

        /// <summary>
        /// The Magic Urn battles' live pick and outcome as the game's own battle scripts read them (the monster
        /// scripts' shared storage 1: pick at +0x24, outcome at +0x28). <c>Known</c> is 0 outside the urn formations,
        /// without a game, or with a native library from before this call existed.
        /// </summary>
        public MagicUrnRecord MagicUrn()
        {
            if (_game == IntPtr.Zero || _noMagicUrn) return default;
            try
            {
                return ffxu_magic_urn_record(_game, out MagicUrnRecord record) != 0 ? record : default;
            }
            catch (EntryPointNotFoundException)
            {
                _noMagicUrn = true;
                return default;
            }
        }
    }
}
