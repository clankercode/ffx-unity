using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B123 (menu-open): the game UI root's paint order, kept without moving a big tree. In UI Toolkit later siblings
    /// paint on top, and moving an element (<c>BringToFront</c>, <c>PlaceBehind</c>, a remove and re-add) rebuilds the
    /// render data of its whole subtree in the next repaint. The Esc menu's layer holds every page of the menu, Settings
    /// included: moving it to the front at its first open cost 9-11 ms of <c>UIElementsRepaintPanels</c> and 3-8 ms of
    /// scripts in the open frame on test-box (every build from 025 to 076; 024, before <c>KeepMenuAbove</c>, opened in 0.7 ms).
    /// <para>
    /// So the root has two tiers. Front layers (the Esc menu, its Saves page and toast, the boot curtain, the bug report,
    /// the developer panels) are marked with <see cref="MarkFront"/> where they are built and are never moved for order's
    /// sake. Anything else that lands after the Esc menu's layer (a battle pop, a target mark, a screen built late) is a
    /// latecomer: <see cref="Settle"/> puts it behind the menu's layer, which costs only that small element's own render data.
    /// A front layer that must come over another front layer at its own open (a developer panel over another) uses
    /// <see cref="Forward"/>, which moves nothing when it is already on top.
    /// </para>
    /// </summary>
    internal static class UiOrder
    {
        private static readonly ConditionalWeakTable<VisualElement, object> Fronts = new ConditionalWeakTable<VisualElement, object>();
        private static readonly object Mark = new object();

        /// <summary>Marks a layer of the root's front tier: <see cref="Settle"/> never moves it.</summary>
        internal static VisualElement MarkFront(VisualElement e)
        {
            if (e != null && !Fronts.TryGetValue(e, out _)) Fronts.Add(e, Mark);
            return e;
        }

        internal static bool IsFront(VisualElement e) => e != null && Fronts.TryGetValue(e, out _);

        /// <summary>
        /// Adds a front layer to the root, after everything (it paints over all that is there), marked front. For layers
        /// built late (a developer panel at its first open, the bug report at its warm-up).
        /// </summary>
        internal static VisualElement AddFront(VisualElement root, VisualElement e)
        {
            MarkFront(e);
            root.Add(e);
            return e;
        }

        /// <summary>
        /// Puts every child of <paramref name="anchor"/>'s parent that comes after the anchor and is not a front layer (a
        /// latecomer) just behind the anchor, keeping the latecomers' own order. The anchor and every front layer keep their
        /// places; children before the anchor are not looked at. Moves nothing when the order is already right, which is every
        /// frame but the ones after a latecomer came; returns how many it moved.
        /// </summary>
        internal static int Settle(VisualElement anchor)
        {
            var root = anchor?.parent;
            if (root == null) return 0;
            int moved = 0;
            for (int i = root.IndexOf(anchor) + 1; i < root.childCount; i++)
            {
                var child = root[i];
                if (IsFront(child)) continue;
                child.PlaceBehind(anchor); // one small element: only its own render data is rebuilt
                moved++;
            }
            return moved;
        }

        /// <summary>
        /// Brings a layer on top of its siblings only when it is not there already (a move rebuilds the subtree's render data;
        /// a layer that is already last costs nothing).
        /// </summary>
        internal static bool Forward(VisualElement e)
        {
            var parent = e?.parent;
            if (parent == null || parent.IndexOf(e) == parent.childCount - 1) return false;
            e.BringToFront();
            return true;
        }
    }
}
