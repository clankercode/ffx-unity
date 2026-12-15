// FFXU (lane B416, save-editor-1): live save-block reader and typed edit queue (native/include/ffx_unity_save_editor.h).
#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;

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
        /// Read-only JSON query of a save-editor section (<c>"party"</c>, <c>"omega"</c>, ...).
        /// Returns false when no game is loaded or the section is unavailable.
        /// </summary>
        public bool SaveEditorState(string section, out string json)
        {
            json = "";
            if (_game == IntPtr.Zero || string.IsNullOrEmpty(section)) return false;
            byte[] buffer = new byte[4096];
            try
            {
                int n = ffxu_save_editor_state(_game, section, buffer, (uint)buffer.Length);
                if (n < 0) return false;
                if (n >= buffer.Length)
                {
                    buffer = new byte[n + 1];
                    n = ffxu_save_editor_state(_game, section, buffer, (uint)buffer.Length);
                    if (n < 0 || n >= buffer.Length) return false;
                }
                json = Encoding.UTF8.GetString(buffer, 0, n);
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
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
