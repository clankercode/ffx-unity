// FFXU (lane B144, text-wrap): shared multiline TextField configuration so every multiline input in FFXU wraps
// at word boundaries, breaks long unbroken words instead of overflowing, and shows a vertical scrollbar when
// content exceeds its height.
#nullable enable
using System;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>Shared configuration for every multiline <see cref="TextField"/> in FFXU.</summary>
    public static class UiTextFields
    {
        /// <summary>
        /// Configures <paramref name="field"/> for multiline word wrapping and automatic vertical scrolling.
        /// Sets <see cref="WhiteSpace.Normal"/> on the field, its inner input container and its <see cref="TextElement"/>
        /// (Unity's default theme puts <c>white-space: nowrap</c> on the input container, which prevents wrapping and
        /// switches the internal <see cref="ScrollView"/> to horizontal scrolling), and clamps <c>min-width</c> to 0
        /// so long unbroken words wrap inside the box instead of stretching flex ancestors.
        /// </summary>
        public static TextField ConfigureMultiline(TextField field)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            field.multiline = true;
            field.verticalScrollerVisibility = ScrollerVisibility.Auto;
            field.style.whiteSpace = WhiteSpace.Normal;
            field.style.minWidth = 0;

            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.whiteSpace = WhiteSpace.Normal;
                input.style.minWidth = 0;
            }

            if (field.Q<ScrollView>() is { } scroll)
            {
                scroll.mode = ScrollViewMode.Vertical;
                scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
                scroll.style.minWidth = 0;
                scroll.contentViewport.style.minWidth = 0;
                scroll.contentContainer.style.minWidth = 0;
            }

            // Inside the input only: a labelled field's first TextElement is its Label, not the text being typed.
            if (input?.Q<TextElement>() is { } textElement)
            {
                textElement.style.whiteSpace = WhiteSpace.Normal;
                textElement.style.minWidth = 0;
            }

            return field;
        }
    }
}
