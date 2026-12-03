using FFXU.Interop;

namespace FFXU.Runtime.UI
{
    /// <summary>The PC menu's calls into the game: its pause (owned, through the host) and Change parameters.</summary>
    internal static class PcMenuCore
    {
        private static readonly object PauseOwner = new object();
        /// <summary>Holds or releases the PC menu's own pause; other holders (the dev overlay, a movie) keep theirs.</summary>
        internal static void Pause(GameHost host, bool on) => host.HoldPause(PauseOwner, on);
        internal static bool ParametersEnabled(FfxGame game) => game.ParametersEnabled;
        internal static long Request(FfxGame game, int action) => game.RequestParameters(action);
        internal static long Result(FfxGame game, long request) => game.ParametersResult(request);
        internal static void CloseUnexpected(FfxGame game) => game.CloseUnexpectedPcMenu();
    }
}
