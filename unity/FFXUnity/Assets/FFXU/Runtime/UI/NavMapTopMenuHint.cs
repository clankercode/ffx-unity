// FFXU (lane B587, airship-game-menu-mouse): the "Right Click: Back" hint at the bottom left of the game's airship top
// menu (List / Input / Search), shown only while the mouse is in use there, as Skip FMV is (the owner, 2026-12-21: "in
// the bottom left there's a good spot for a msg"). Its key is a B465 badge (Ui.Hint), the look follows Classic.
#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class NavMapTopMenuHint
    {
        /// <summary>The line: a mouse key badge and its action (HintLine knows <c>[Right Click]</c>).</summary>
        internal const string Template = "[Right Click]: Back";
        internal const string LayerName = "navmap-top-hint-safe";

        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);

        /// <summary>Pure visibility: shown after the pointer moves on the top menu, hidden after it idles or the menu goes.</summary>
        internal sealed class Controller
        {
            internal const double IdleHideSeconds = CursorPolicy.HideAfter;
            private bool _seenMove;
            private double _lastMoveAt;

            internal bool Visible { get; private set; }

            internal bool Tick(bool onMenu, bool pointerMoved, double now)
            {
                if (!onMenu)
                {
                    _seenMove = false;
                    return Visible = false;
                }
                if (pointerMoved)
                {
                    _seenMove = true;
                    _lastMoveAt = now;
                }
                return Visible = _seenMove && now - _lastMoveAt < IdleHideSeconds;
            }
        }

        private readonly VisualElement _layer, _box;
        private readonly Label _label;
        private readonly Controller _controller = new Controller();
        private bool _shown, _classic, _texted;

        internal bool Visible => _shown;
        internal Rect Bounds => _box.worldBound;

        internal NavMapTopMenuHint(VisualElement root)
        {
            _layer = UiOrder.MarkFront(SafeArea.Attach(
                new VisualElement { name = LayerName, pickingMode = PickingMode.Ignore }, root));
            _box = new VisualElement { name = "navmap-top-hint", pickingMode = PickingMode.Ignore };
            _box.AddToClassList("navmap-top-hint");
            _box.usageHints = UsageHints.DynamicTransform;
            _layer.Add(_box);
            _label = Ui.Label(_box, "navmap-top-hint-text");
            _label.pickingMode = PickingMode.Ignore;
            _box.style.translate = OffScreen;
        }

        /// <summary>Once a frame (LateUpdate): <paramref name="onMenu"/> from the top menu's host; no allocation.</summary>
        internal void Tick(bool onMenu, bool classic, double now)
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            bool moved = mouse != null && (mouse.delta.ReadValue().sqrMagnitude > 0f
                || mouse.rightButton.wasPressedThisFrame || mouse.leftButton.wasPressedThisFrame);
            bool show = _controller.Tick(onMenu, moved, now);
            if (show && !_texted)
            {
                Ui.Hint(_label, Template); // the device's name for the key, cached by HintLine
                _texted = true;
            }
            if (classic != _classic)
            {
                _classic = classic;
                _box.EnableInClassList("navmap-top-hint-classic", classic);
            }
            if (show == _shown) return;
            _shown = show;
            _box.style.translate = show ? OnScreen : OffScreen;
        }
    }
}
