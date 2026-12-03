#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        private const string SaveLibraryName = NativeMethods.Library;
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_save_availability(IntPtr game);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_save_book(IntPtr game);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_request_save_pack(IntPtr game);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_take_save_pack(IntPtr game, [Out] byte[] bytes, uint len, [Out] byte[] text, uint cap);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_request_load_pack(IntPtr game, byte[] bytes, uint len, int book);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_take_save_load(IntPtr game, [Out] byte[] text, uint cap);

        public int SaveAvailability => ffxu_save_availability(_game);
        public bool AnywhereActive => ffxu_save_book(_game) == 1;
        public bool RequestSavePack() => ffxu_request_save_pack(_game) == 1;
        public bool RequestSaveLoad(byte[] bytes, bool classic) => ffxu_request_load_pack(_game, bytes, (uint)bytes.Length, classic ? 0 : 1) == 1;
        public int TakeSavePack(byte[] bytes, byte[] text) => ffxu_take_save_pack(_game, bytes, (uint)bytes.Length, text, (uint)text.Length);
        public int TakeSaveLoad(byte[] text) => ffxu_take_save_load(_game, text, (uint)text.Length);
        public static string SaveResponseText(byte[] bytes)
        {
            int end = Array.IndexOf(bytes, (byte)0);
            return Encoding.UTF8.GetString(bytes, 0, end < 0 ? bytes.Length : end);
        }
    }
}
