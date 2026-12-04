#nullable enable
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Where the battle's screen-anchored UI goes: one container that fills the panel. The turn order bar, the
    /// party's gauges, the command window and the results lay themselves out against its edges, so a safe area for
    /// wide and narrow screens only has to size this element (it is found by name).
    /// </summary>
    internal static class BattleLayout
    {
        internal const string Name = "battle-safe";
        /// <summary>The space kept clear at the container's edges, in panel units.</summary>
        internal const float Margin = 24;

        internal static VisualElement Container(VisualElement root)
        {
            if (root.Q(Name) is { } found) return found;
            var e = new VisualElement { name = Name, pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.left = e.style.top = e.style.right = e.style.bottom = 0;
            // lane B14: BattleHudView.Cover moves it off screen under the Esc menu; a dynamic transform keeps that cheap
            e.usageHints = UsageHints.DynamicTransform;
            root.Add(e);
            return e;
        }
    }
}
