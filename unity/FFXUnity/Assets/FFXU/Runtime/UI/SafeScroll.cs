// FFXU: ScrollView.ScrollTo throws ArgumentException ("not a child of the ScrollView content-container") when the
// element was removed since it was picked, e.g. a row kept for a re-scroll on the next frame and then dropped by a
// rebuild in that frame (owner's build 208 log: ModActionsView.Tick, five times). It also throws (a null reference
// inside UI Toolkit) on a scroll view that is not on a panel. Every FFXU scroll goes through here; SafeScrollTests
// fails on a bare ScrollTo call anywhere in FFXU's shipped code. Skipping is only right where the caller looks the
// element up again on its own: a caller that keeps a row for a later scroll must follow the row's new element itself
// (ModActionsView.Tick does).
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal static class SafeScroll
    {
        /// <summary>Whether <paramref name="child"/> is still inside <paramref name="scroll"/>'s content.</summary>
        internal static bool HoldsRow(ScrollView scroll, VisualElement child) =>
            scroll != null && child != null && scroll.contentContainer.Contains(child);

        /// <summary>Scrolls <paramref name="scroll"/> to <paramref name="child"/> if the scroll is on a panel and the
        /// child is still inside its content; otherwise does nothing. Returns whether it scrolled.</summary>
        internal static bool ScrollToIfChild(this ScrollView scroll, VisualElement child)
        {
            if (!HoldsRow(scroll, child) || scroll.panel == null) return false;
            scroll.ScrollTo(child);
            return true;
        }
    }
}
