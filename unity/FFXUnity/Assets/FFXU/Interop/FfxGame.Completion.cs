#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B400 (completionist): read-only completion state of the save (ffxu_completion_record) and the NavMap's
    // selected destination (ffxu_completion_navmap). Header: native/include/ffx_unity_completion.h. Nothing is
    // written to the game.
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_completion_read(IntPtr g, [Out] byte[] out_);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_completion_navmap(IntPtr g, [Out] byte[] out_);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_completion_navmap_list(IntPtr g, [Out] byte[] out_, int cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_completion_navmap_cursor(IntPtr g, [Out] int[] out_);

        private bool _noCompletionRead;
        private bool _noCompletionNavMapCursor;
        private bool _noCompletionNavMap;
        private bool _noCompletionNavMapList;

        /// <summary>Byte size of <c>ffxu_completion_record</c> (232; the C# side reads it by offset, see ModHost.Api49).</summary>
        public const int CompletionRecordBytes = 232;

        /// <summary>Byte size of <c>ffxu_completion_navmap</c> (5 x 4).</summary>
        public const int CompletionNavMapBytes = 20;

        /// <summary>
        /// Reads the save's completion bytes into <paramref name="buffer"/> (at least
        /// <see cref="CompletionRecordBytes"/>). True when a save was read, false without a game, while shut, with a
        /// short buffer, or on an older native library.
        /// </summary>
        public bool CompletionRead(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noCompletionRead || buffer == null || buffer.Length < CompletionRecordBytes)
                return false;
            try
            {
                return ffxu_completion_read(_game, buffer) != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noCompletionRead = true;
                return false;
            }
        }

        /// <summary>
        /// Reads the NavMap's selected destination into <paramref name="buffer"/> (at least
        /// <see cref="CompletionNavMapBytes"/>). True while the NavMap runs and its variables were read, false
        /// without a game, while shut, or on an older native library.
        /// </summary>
        public bool CompletionNavMap(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noCompletionNavMap || buffer == null || buffer.Length < CompletionNavMapBytes)
                return false;
            try
            {
                return ffxu_completion_navmap(_game, buffer) != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noCompletionNavMap = true;
                return false;
            }
        }

        /// <summary>
        /// Lane B587 (airship-game-menu-mouse): reads the NavMap event's cursor alone into <paramref name="buffer"/>
        /// (3 ints: active, row = v7, last row = v16) whatever its list holds, so the game's own top menu
        /// (List / Input / Search: v16 = 2, no list yet) reads too. True while active; false without a game, while
        /// shut, with a short buffer, or on a native library without <c>ffxu_completion_navmap_cursor</c>.
        /// </summary>
        public bool CompletionNavMapCursor(int[] buffer)
        {
            if (_game == IntPtr.Zero || _noCompletionNavMapCursor || buffer == null || buffer.Length < 3) return false;
            try
            {
                return ffxu_completion_navmap_cursor(_game, buffer) != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noCompletionNavMapCursor = true;
                return false;
            }
        }

        /// <summary>
        /// Lane B463b (airship-map-design): reads the NavMap's whole destination list (the script's v18[0..=v16], in
        /// the list's order: ids 1..26) into <paramref name="buffer"/> and returns its row count. 0 without a game,
        /// while the NavMap is not on its list, when the list does not fit the buffer, or on a native library without
        /// the export (<c>ffxu_completion_navmap_list</c>); the buffer is untouched then.
        /// </summary>
        public int CompletionNavMapList(byte[] buffer)
        {
            if (_game == IntPtr.Zero || _noCompletionNavMapList || buffer == null || buffer.Length == 0) return 0;
            try
            {
                return Math.Max(0, ffxu_completion_navmap_list(_game, buffer, buffer.Length));
            }
            catch (EntryPointNotFoundException)
            {
                _noCompletionNavMapList = true;
                return 0;
            }
        }
    }
}
