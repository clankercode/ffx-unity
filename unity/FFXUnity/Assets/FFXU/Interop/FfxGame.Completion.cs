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

        private bool _noCompletionRead;
        private bool _noCompletionNavMap;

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
    }
}
