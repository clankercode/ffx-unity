using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.UI
{
    internal static class PcMenuCore
    {
        private static bool _hasPause = true;
        private static bool _hasParameters = true;
        internal static void Pause(FfxGame game, bool on)
        {
            if (_hasPause)
                try { game.SetPcMenuPaused(on); return; }
                catch (System.EntryPointNotFoundException) { _hasPause = false; }
            Debug.Log(on ? "ffx: PC menu pause requested (native seam unavailable)" : "ffx: PC menu resume requested (native seam unavailable)");
        }
        internal static bool ParametersEnabled(FfxGame game)
        {
            if (_hasParameters)
                try { return game.ParametersEnabled; }
                catch (System.EntryPointNotFoundException) { _hasParameters = false; }
            return false;
        }
        internal static long Request(FfxGame game, int action) => _hasParameters ? game.RequestParameters(action) : 0;
        internal static long Result(FfxGame game, long request) => _hasParameters ? game.ParametersResult(request) : -1;
        internal static void CloseUnexpected(FfxGame game)
        {
            if (_hasParameters)
                try { game.CloseUnexpectedPcMenu(); }
                catch (System.EntryPointNotFoundException) { _hasParameters = false; }
        }
    }
}
