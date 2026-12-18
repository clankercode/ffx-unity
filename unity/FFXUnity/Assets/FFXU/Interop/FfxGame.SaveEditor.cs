// FFXU (lane B416, save-editor-1): live save-block reader and typed edit queue (native/include/ffx_unity_save_editor.h).
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_save_editor_state(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string section, [Out] byte[] buf, uint cap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern long ffxu_save_editor_apply(IntPtr g, [MarshalAs(UnmanagedType.LPUTF8Str)] string requestJson);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_save_editor_result(IntPtr g, long ticket, [Out] byte[] buf, uint cap);

        /// <summary>
        /// Read-only JSON query of a save-editor section (<c>"party"</c>, <c>"abilities:0"</c>, ...). Returns false when no
        /// game is loaded or the section is unknown; <see cref="LastStateRead"/> then says which.
        /// </summary>
        public bool SaveEditorState(string section, out string json)
        {
            json = "";
            if (_game == IntPtr.Zero || string.IsNullOrEmpty(section))
            {
                LastStateRead = "save editor '" + section + "': no game";
                return false;
            }
            try { return TryReadText("save editor", section, (b, n) => ffxu_save_editor_state(_game, section, b, n), 16384, out json); }
            catch (EntryPointNotFoundException)
            {
                LastStateRead = "save editor '" + section + "': the native library has no such reader";
                return false;
            }
        }

        /// <summary>
        /// Queues a validated JSON save-block edit on the game thread at the next frame boundary. Returns a ticket
        /// (&gt; 0), or 0 with <see cref="LastError"/> set when refused at once.
        /// </summary>
        public long SaveEditorApply(string requestJson)
        {
            if (_game == IntPtr.Zero || string.IsNullOrEmpty(requestJson)) return 0;
            try { return ffxu_save_editor_apply(_game, requestJson); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        /// <summary>The ticket's JSON once the game thread ran it.</summary>
        public GrantState SaveEditorResult(long ticket, out string json) =>
            ReadCheatResult(ticket, ffxu_save_editor_result, out json);
    }
}
