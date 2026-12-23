// FFXU (lane B602, mp-world-marks): the room map's foot, the legend at its left and the key hints at its right. A room with
// every kind of marker fills the legend; the hints then give way instead of lying under it.
#nullable enable
using UnityEngine.UIElements;

namespace FFXU.Runtime.RoomMap
{
    internal sealed class MapFoot
    {
        /// <summary>The least that stays free between the legend and the hints (UI units).</summary>
        internal const float Gap = 16;
        internal const string BareClass = "map-foot-bare", WrapClass = "map-foot-wrap";

        private readonly VisualElement _foot, _legend, _hints;
        /// <summary>The hints' width with their words and as keys alone, as last laid out (0: not laid out yet).</summary>
        private float _whole, _bare;

        /// <summary>0: the hints whole. 1: their keys alone. 2: the same, and the legend in two rows (it can be wider than the foot by itself).</summary>
        internal int Level { get; private set; }

        internal MapFoot(VisualElement foot, VisualElement legend, VisualElement hints)
        {
            _foot = foot; _legend = legend; _hints = hints;
            legend.AddToClassList("map-legend");
            hints.AddToClassList("map-hints");
        }

        /// <summary>One legend entry with its text; its icons go before the text.</summary>
        internal static VisualElement Item(VisualElement legend, string text, bool shown)
        {
            var item = new VisualElement { pickingMode = PickingMode.Ignore };
            item.AddToClassList("map-legend-item");
            var label = new Label(text) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList("map-legend-text");
            item.Add(label);
            if (!shown) item.style.display = DisplayStyle.None;
            legend.Add(item);
            return item;
        }

        /// <summary>How much of the hints fits beside a legend that wide; a width not known yet counts as fitting.</summary>
        internal static int LevelFor(float inner, float legend, float whole, float bare) =>
            legend + Gap + whole <= inner ? 0 : legend + Gap + bare <= inner ? 1 : 2;

        /// <summary>What the legend needs in one row, whether or not it is in one now.</summary>
        private float LegendWidth()
        {
            float sum = 0;
            for (int i = 0; i < _legend.childCount; i++)
            {
                var item = _legend[i];
                if (item.resolvedStyle.display != DisplayStyle.None) sum += item.layout.width + item.resolvedStyle.marginRight;
            }
            return sum;
        }

        /// <summary>Called while the map shows; does something only when the legend, the panel or the hints changed.</summary>
        internal void Fit()
        {
            float inner = _foot.contentRect.width, legend = LegendWidth(), hints = _hints.layout.width;
            if (!(inner > 1) || !(legend > 1) || !(hints > 1)) return;
            if (Level == 0) _whole = hints; else _bare = hints;
            int level = LevelFor(inner, legend, _whole, _bare);
            if (level == Level) return;
            // the keys alone are measured before the legend is wrapped for them
            if (level == 2 && _bare <= 0) level = 1;
            Level = level;
            _foot.EnableInClassList(BareClass, level >= 1);
            _foot.EnableInClassList(WrapClass, level >= 2);
        }
    }
}
