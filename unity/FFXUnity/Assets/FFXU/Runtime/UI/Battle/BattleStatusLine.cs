#nullable enable
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// The battle's one-line status window ("Stole Grenade!", an item used, "Ability learned", an escape, an analysis):
    /// the game's <c>g_BtlSimpleHelpMes</c> line 0 (its message cue), else line 1 (the sign window: the name of the item
    /// or ability being used), expanded by the native library (<see cref="UiText.BattleStatus"/>),
    /// drawn at the top centre for as long as the game shows it (lane B21). It lives in the battle's safe area, so the
    /// Esc menu's rule that moves the battle's screen UI away (<c>BattleHudView.Cover</c>) hides it too.
    /// </summary>
    internal sealed class BattleStatusLine
    {
        private readonly VisualElement _box;
        private readonly Label _text;
        private string _shown = "";

        internal BattleStatusLine(VisualElement root)
        {
            var safe = BattleLayout.Container(root);
            _box = new VisualElement { name = "battle-status", pickingMode = PickingMode.Ignore };
            _box.AddToClassList("battle-status");
            safe.Add(_box);
            _text = Ui.Label(_box, "battle-status-text");
            Ui.Show(_box, false);
        }

        /// <summary>Lane B280: the line's box is 40% of the battle area wide at 100%, centred; it keeps that size in
        /// panel units at a smaller Interface scale and grows with a larger one (up to 80%), as <see cref="ScaledBox"/>
        /// does.</summary>
        internal const float WidthAt100 = 0.40f, MaxWidth = 0.80f;

        internal static void FitWidth(VisualElement box, float grow)
        {
            float w = ScaledBox.Share(WidthAt100, grow, MaxWidth), inset = (1f - w) / 2f;
            var s = box.style;
            if (ScaledBox.Differs(s.left, inset)) s.left = ScaledBox.Pct(inset);
            if (ScaledBox.Differs(s.right, inset)) s.right = ScaledBox.Pct(inset);
        }

        /// <summary>The line shown now ("" none), for the checks.</summary>
        internal string Shown => _shown;

        internal void Render(Snapshot s, UiText text)
        {
            string line = s.World.Battle ? text.BattleStatus(s) : "";
            if (_shown.Length > 0) FitWidth(_box, ScaledBox.Grow()); // lane B280: a still box costs two compares
            if (line == _shown) return;
            _shown = line;
            Ui.Text(_text, line);
            Ui.Show(_box, line.Length > 0);
            if (line.Length > 0) FitWidth(_box, ScaledBox.Grow());
        }
    }
}
