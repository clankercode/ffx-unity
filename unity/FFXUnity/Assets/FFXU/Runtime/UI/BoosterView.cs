using System.Collections.Generic;
using FFXU.Api;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class BoosterView
    {
        private readonly VisualElement _badge, _tip;
        /// <summary>Lane B349: live booster badge and tip panels for shared HUD keep-out avoidance.</summary>
        internal VisualElement BadgeElement => _badge;
        internal VisualElement TipElement => _tip;
        private readonly Label _badges, _tipText;
        private readonly List<string> _active = new();
        private int _key = -1;
        private bool _hudOffset;
        /// <summary>Lane B588: a showcase clip hides the booster badge (the boosters it turns on are a capture aid,
        /// not part of the scene); set and cleared by <c>ShowcaseClip</c> only.</summary>
        internal static bool ShowcaseHide;
        // Both panels use the 1280×720 reference units FpsHud uses; with the HUD showing they move down below it.
        private const float BadgeTop = 22, TipTop = 105;
        internal BoosterView(VisualElement root)
        {
            root = Ui.Safe(root); // lane B11
            _badge = Ui.Panel(root, "booster-badges"); _badge.style.left = 30; _badge.style.top = BadgeTop;
            _badges = Ui.Label(_badge, "ui-title");
            _tip = Ui.Panel(root, "game-tip", 530); _tip.style.left = 30; _tip.style.top = TipTop;
            _tipText = Ui.Label(_tip);
            Ui.Show(_badge, false); Ui.Show(_tip, false);
        }

        internal void Render(Snapshot s, FlashScreens flash, double now)
        {
            if (_hudOffset != FpsHud.IsShowing)
            {
                _hudOffset = FpsHud.IsShowing;
                float badgeTop = _hudOffset ? FpsHud.BottomRef + 6 : BadgeTop;
                _badge.style.top = badgeTop;
                _tip.style.top = TipTop + (badgeTop - BadgeTop);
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
            Ui.Show(_badge, _active.Count != 0 && !s.Menus.EscMenu && !ShowcaseHide);
            Ui.Show(_tip, now < flash.TipUntil && !s.Menus.EscMenu);
            if (now < flash.TipUntil) Ui.Text(_tipText, flash.Tip);
        }
    }
}
