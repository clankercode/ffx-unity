using System.Collections.Generic;
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class BoosterView
    {
        private readonly VisualElement _badge, _tip;
        private readonly Label _badges, _tipText;
        private readonly List<string> _active = new();
        private int _key = -1;
        private bool _hudOffset;
        internal BoosterView(VisualElement root)
        {
            _badge = Ui.Panel(root, "booster-badges"); _badge.style.left = 30; _badge.style.top = 22;
            _badges = Ui.Label(_badge, "ui-title");
            _tip = Ui.Panel(root, "game-tip", 530); _tip.style.left = 30; _tip.style.top = 105;
            _tipText = Ui.Label(_tip);
            Ui.Show(_badge, false); Ui.Show(_tip, false);
        }

        internal void Render(Snapshot s, FlashScreens flash, double now)
        {
            if (_hudOffset != FpsHud.IsShowing)
            {
                _hudOffset = FpsHud.IsShowing;
                // Both panels use the same 720p reference scale. The HUD ends at y=40.
                _badge.style.top = _hudOffset ? 46 : 22;
                _tip.style.top = _hudOffset ? 129 : 105;
            }
            var b = s.Boosters;
            int key = b.SpeedLevel | b.Encounters << 8 | (b.AutoBattle ? 1 << 16 : 0) | (b.Powerup ? 1 << 17 : 0);
            if (key != _key)
            {
                _key = key; _active.Clear();
                if (b.SpeedLevel > 0) _active.Add(b.SpeedLevel == 1 ? "Turbo ×2" : "Turbo ×4");
                if (b.Powerup) _active.Add("Supercharge");
                if (b.Encounters != 1) _active.Add(b.Encounters == 0 ? "No encounters" : "Frequent encounters");
                if (b.AutoBattle) _active.Add("Auto battle");
                Ui.Text(_badges, string.Join("   /   ", _active));
            }
            Ui.Show(_badge, _active.Count != 0 && !s.Menus.EscMenu);
            Ui.Show(_tip, now < flash.TipUntil && !s.Menus.EscMenu);
            if (now < flash.TipUntil) Ui.Text(_tipText, flash.Tip);
        }
    }
}
