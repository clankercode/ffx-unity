// FFXU (lane B44, debug-launcher): the launcher's own entries (those no other feature registers).
#nullable enable

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Entries of features that have no component of their own to register from: the FPS HUD (its key, <c>-</c>, is read
    /// by <see cref="FpsHud"/>, which has no instance of its own). F12's panel, the operations menu, the room map and F9's
    /// frame times register themselves where they are built; the test helper registers in <c>TestHelper</c>.
    /// </summary>
    internal static class LauncherBuiltIns
    {
        private static bool _registered;

        internal static void Register()
        {
            if (_registered) return;
            _registered = true;
            LauncherEntries.Toggle("fps-hud", "FPS HUD (-)", "FPS over the last half second and a 240-frame graph, top left.",
                () => FpsHud.Requested, v => FpsHud.Visible = v);
            LauncherEntries.Add("atel-view", "Atel scripts", "Read-only Atel script disassembly and live VM worker inspector.",
                AtelView.OpenFromLauncher);
            LauncherEntries.Add("enemy-editor", "Enemies editor", "Edit monster stats, elements, statuses, rewards, formations and encounters as a file mod.",
                EnemyEditorView.OpenFromLauncher);
        }
    }
}
