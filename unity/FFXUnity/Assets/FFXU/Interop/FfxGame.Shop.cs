#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B102 (shop): active item/weapon shop state (native/include/ffx_unity_shop.h, ffxu_shop_state).
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_shop_state(IntPtr g, out NativeMethods.Buffer state);

        private bool _noShopState;

        /// <summary>
        /// Copies the newest update's shop state record ("FXSH", version 1) into <paramref name="buffer"/>, grown when
        /// needed. Returns its length, or 0 without a game, while no shop is open, or on a native library from before
        /// this call existed.
        /// </summary>
        public int ShopState(ref byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noShopState) return 0;
            try
            {
                return ffxu_shop_state(_game, out var held) <= 0 ? 0 : CopyInto(held, ref buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _noShopState = true;
                return 0;
            }
        }
    }
}
