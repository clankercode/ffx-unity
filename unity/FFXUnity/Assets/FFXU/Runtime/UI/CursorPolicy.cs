namespace FFXU.Runtime.UI
{
    /// <summary>
    /// When the mouse cursor shows (the owner, 2026-12-04): always while a menu that takes clicks is up, and in play
    /// until the mouse has been idle for <see cref="HideAfter"/> seconds (with "Auto-hide cursor" on). Any movement,
    /// scroll or press shows it again. <see cref="Ui"/> applies it every frame, before anything that can return early.
    /// </summary>
    internal static class CursorPolicy
    {
        internal const double HideAfter = 2.5;

        /// <summary>Whether the cursor shows now; <paramref name="lastPointer"/> keeps the last time the mouse was
        /// used (or a menu was up), so play starts its idle count from there.</summary>
        internal static bool Visible(bool menu, bool autoHide, bool used, double now, ref double lastPointer)
        {
            if (menu || !autoHide || used) { lastPointer = now; return true; }
            return now - lastPointer < HideAfter;
        }
    }
}
