using System.Runtime.InteropServices;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.UI
{
    internal static class PcMenuCore
    {
        private static bool _hasPause = true;
        private static bool _hasParameters = true;
        private const string Library = "ffx_unity_core";
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int ffxu_set_paused(System.IntPtr game, int on);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int ffxu_parameters_enabled(System.IntPtr game);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern long ffxu_parameters_request(System.IntPtr game, int action);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern int ffxu_parameters_result(System.IntPtr game, long request);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] private static extern void ffxu_pc_menu_close(System.IntPtr game);

        internal static void Pause(FfxGame game, bool on)
        {
            if (_hasPause)
                try { ffxu_set_paused(game.EditorHandle, on ? 1 : 0); return; }
                catch (System.EntryPointNotFoundException) { _hasPause = false; }
            Debug.Log(on ? "ffx: PC menu pause requested (native seam unavailable)" : "ffx: PC menu resume requested (native seam unavailable)");
        }
        internal static bool ParametersEnabled(FfxGame game)
        {
            if (_hasParameters)
                try { return ffxu_parameters_enabled(game.EditorHandle) > 0; }
                catch (System.EntryPointNotFoundException) { _hasParameters = false; }
            return false;
        }
        internal static long Request(FfxGame game, int action) => _hasParameters ? ffxu_parameters_request(game.EditorHandle, action) : 0;
        internal static int Result(FfxGame game, long request) => _hasParameters ? ffxu_parameters_result(game.EditorHandle, request) : -1;
        internal static void CloseUnexpected(FfxGame game)
        {
            if (_hasParameters) ffxu_pc_menu_close(game.EditorHandle);
        }
    }
}
