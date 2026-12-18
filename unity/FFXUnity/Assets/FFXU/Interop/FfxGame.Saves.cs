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
        private static extern int ffxu_load_availability(IntPtr game);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_saves_test_hook(IntPtr game, int action);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_request_battle_leave(IntPtr game);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_take_save_guard(IntPtr game, [Out] byte[] text, uint cap);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_save_book(IntPtr game);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_request_save_pack(IntPtr game);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_take_save_pack(IntPtr game, [Out] byte[] bytes, uint len, [Out] byte[] text, uint cap);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_validate_save_load(IntPtr game, byte[] bytes, uint len, int book);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_request_load_pack(IntPtr game, byte[] bytes, uint len, int book);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_take_save_load(IntPtr game, [Out] byte[] text, uint cap);

        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_set_owned_save_screen(IntPtr game, int on);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_save_screen(IntPtr game);
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_close_save_screen(IntPtr game);

        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_save_picture(uint place, float x, float y, float z, int japanese, out NativeMethods.Buffer bytes);

        public static byte[] SavePicture(int place, float[] position, bool japanese) =>
            Bytes(ffxu_save_picture((uint)place, position[0], position[1], position[2], japanese ? 1 : 0, out var bytes), bytes);

        public bool OwnSaveScreen() => ffxu_set_owned_save_screen(_game, 1) == 1;
        public int SaveScreen => ffxu_save_screen(_game);
        public bool CloseSaveScreen() => ffxu_close_save_screen(_game) == 1;
        /// <summary>Whether a save can be made here, as of the game's last update: 0 unknown, 1 free control in the
        /// field, 7 a cutscene in a playable room (lane B546: the save loads at the room's entrance), 2 blocked (a movie,
        /// a menu, a map change, a screen fade, a mini-game), 3 battle, 4 the title, 8 the game's own save screen,
        /// 9 name entry, 10 a blitzball match (the frontend's <c>SaveRules.SaveReason</c> says each).</summary>
        public int SaveAvailability => ffxu_save_availability(_game);
        /// <summary>Whether a save can be loaded here, as of the game's last update (the check the load itself makes;
        /// lane B148): 0 unknown, 1 allowed (free control in the field, or the title's menu or Load page), 7 allowed,
        /// leaving what runs (a cutscene, dialogue, a movie, a menu), 3 battle (leave it first:
        /// <see cref="RequestBattleLeave"/>), 5 the map is changing, 6 the title is not ready yet, 8 the game's save
        /// screen is open or writing, 9 name entry is open, 10 a blitzball match is running, 11 a battle's game over
        /// is running, 2 no event runs yet.</summary>
        public int LoadAvailability => ffxu_load_availability(_game);
        /// <summary>Lane B148: ends the active battle as an escape through the game's own end-of-battle path, so that a
        /// load can follow in the field. The outcome arrives in <see cref="RequestResults"/> ("battle leave: ...").</summary>
        public bool RequestBattleLeave()
        {
            try { return ffxu_request_battle_leave(_game) == 1; }
            catch (EntryPointNotFoundException) { return false; }
        }
        [DllImport(SaveLibraryName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int ffxu_request_battle_force_end(IntPtr game);
        /// <summary>Lane B434: a load's way out of a battle that stays busy (a command that never ends): the game's own
        /// soft-reset end with <c>END_KIND</c> 5 (back to the field) at the next frame boundary, when the game's
        /// soft-reset gates allow it. The outcome arrives in <see cref="RequestResults"/> ("battle force end: ...").</summary>
        public bool RequestBattleForceEnd()
        {
            try { return ffxu_request_battle_force_end(_game) == 1; }
            catch (EntryPointNotFoundException) { return false; }
        }
        /// <summary>The game's own save writes since the last call, as a JSON array of
        /// <c>{"book","slot","kind","playSeconds"}</c> (book 0 Classic, 1 Anywhere; kind <c>saved</c>, <c>kept</c>: the
        /// write left the slot empty and its last good copy was put back, or <c>failed</c>: the same with no copy).
        /// Returns 0 when nothing happened, the text's length, or -2 when <paramref name="text"/> is too small.</summary>
        public int TakeSaveGuard(byte[] text) => ffxu_take_save_guard(_game, text, (uint)text.Length);
        /// <summary>Self-checks only. Action 1: back to the title as a game over goes, from free control in the field.
        /// Action 2: the game's next save write stops the game between its open and its write. Action 3: the game's
        /// next save write fails after its open emptied the file.</summary>
        public bool SavesTestHook(int action) => ffxu_saves_test_hook(_game, action) == 1;
        public bool AnywhereActive => ffxu_save_book(_game) == 1;
        public bool RequestSavePack() => ffxu_request_save_pack(_game) == 1;
        /// <summary>Lane B148 (review): validates size, playable map, CRC and target book folder before leaving a
        /// battle for a load. False sets <see cref="LastError"/>.</summary>
        public bool ValidateSaveLoad(byte[] bytes, bool classic)
        {
            if (bytes == null || bytes.Length != 0x6900) return false;
            try { return ffxu_validate_save_load(_game, bytes, (uint)bytes.Length, classic ? 0 : 1) == 1; }
            catch (EntryPointNotFoundException) { return true; }
        }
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
