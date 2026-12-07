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
            // lane B138: the editors on the shared backend (ffxu_editor_call) and record view
            LauncherEntries.Add("kernel-editor", "Kernel tables", "Edit items, abilities, equipment, treasure, shops, characters and kernel text as a file mod (after a restart).",
                KernelEditorView.OpenFromLauncher);
            LauncherEntries.Add("text-editor", "Text", "Edit scene, battle, menu and kernel text with the other languages beside it (scenes and battles at their next load).",
                TextEditorView.OpenFromLauncher);
        }
    }
}
