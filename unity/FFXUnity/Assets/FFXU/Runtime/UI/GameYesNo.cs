using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// How FFXU draws one of the game's own yes/no windows (the record at <c>MN2_LIST_MAX2</c> that the shop's
    /// buy/sell/equip confirms and the equipment page's HP/MP warning read). The game's
    /// <c>TOMenuDrawYesNoWindow</c> stacks the two choices, the first ("Yes", cursor 0) above the second ("No",
    /// cursor 1), and <c>TOMenuCtrlYesNoWindow</c> starts on the second and flips with up or down. So FFXU's
    /// buttons go in the same order, one above the other, on the right of the card (B163, the owner: "'no' and
    /// 'yes' on RHS and stacked"); the drivers already walk the cursor with Up.
    /// </summary>
    internal static class GameYesNo
    {
        /// <summary>The game's cursor value for the first choice ("Yes"); any other value is the second.</summary>
        internal const int YesCursor = 0;

        /// <summary>Gap between the stacked choices, in UI pixels.</summary>
        internal const float Gap = 6f;

        /// <summary>Whether the choice (<paramref name="yes"/>) has the game's cursor.</summary>
        internal static bool Selected(bool yes, int cursor) => yes ? cursor == YesCursor : cursor != YesCursor;

        /// <summary>
        /// Lays the choice buttons in <paramref name="row"/> out as the game does: a column on the right, in child
        /// order (callers add Yes first). Inline styles, so every page's own sheet keeps its button look.
        /// </summary>
        internal static void Stack(VisualElement row)
        {
            row.style.flexDirection = FlexDirection.Column;
            row.style.alignItems = Align.FlexEnd;
            row.style.justifyContent = Justify.FlexStart;
            int i = 0;
            foreach (var child in row.Children())
            {
                child.style.marginLeft = 0;
                child.style.marginRight = 0;
                child.style.marginTop = i == 0 ? 0 : Gap;
                child.style.marginBottom = 0;
                i++;
            }
        }
    }
}
