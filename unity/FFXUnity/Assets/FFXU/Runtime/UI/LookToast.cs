// FFXU (lane B86, look-toast): short status message on F7 (Classic, Remastered, or command-line pinned).
#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Shows which look is on for about <see cref="DurationSeconds"/> seconds whenever F7 is pressed. One box,
    /// top-centred in the UI safe area: a second press replaces the text and restarts the timer (no stack).
    /// Hidden off-screen by translate on a <see cref="UsageHints.DynamicTransform"/> element (as
    /// <see cref="PauseView"/>'s speed notice), with pre-built constant strings, so the F7 press frame and steady
    /// display frames allocate nothing.
    /// </summary>
    internal sealed class LookToast
    {
        internal const double DurationSeconds = 2.0;
        internal const string KeyHint = "F7";
        internal const string RemasteredText = "Look: Remastered";
        internal const string ClassicText = "Look: Classic";
        internal const string PinnedRemasteredText = "Look: Remastered (set by the command line)";
        internal const string PinnedClassicText = "Look: Classic (set by the command line)";

        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);
        private static readonly Color RemasteredAccent = new Color32(132, 200, 186, 255);
        private static readonly Color ClassicAccent = new Color32(243, 199, 135, 255);
        private static readonly Color PinnedAccent = new Color32(143, 169, 168, 255);

        private readonly VisualElement _host, _box;
        private readonly Label _key, _text;
        private bool _shown;
        private double _until;
        private int _accent = -1;

        internal LookToast(VisualElement parent)
        {
            _host = new VisualElement { name = "look-toast-host", pickingMode = PickingMode.Ignore };
            _host.AddToClassList("look-toast-host");
            parent.Add(_host);
            _box = new VisualElement { name = "look-toast", pickingMode = PickingMode.Ignore };
            _box.AddToClassList("look-toast");
            _box.usageHints = UsageHints.DynamicTransform | UsageHints.DynamicColor;
            _host.Add(_box);
            _key = Ui.Label(_box, "look-toast-key", KeyHint);
            _text = Ui.Label(_box, "look-toast-text", RemasteredText);
            _box.style.translate = OffScreen;
        }

        /// <summary>The line shown for the current look and pin state (constant strings: zero allocation).</summary>
        internal static string Message(bool classic, bool pinned) =>
            pinned
                ? (classic ? PinnedClassicText : PinnedRemasteredText)
                : (classic ? ClassicText : RemasteredText);

        internal bool Shown => _shown;
        internal string Text => _shown ? _text.text : "";
        internal string Key => _key.text;
        internal Rect Bounds => _box.worldBound;
        internal VisualElement Host => _host;
        internal VisualElement Box => _box;
        internal double Until => _until;

        /// <summary>Shows (or replaces) the toast for <see cref="DurationSeconds"/> seconds from <paramref name="now"/>.</summary>
        internal void Show(bool classic, bool pinned, double now)
        {
            Ui.Text(_text, Message(classic, pinned));
            int accent = pinned ? 2 : classic ? 1 : 0;
            if (accent != _accent)
            {
                _accent = accent;
                _box.style.borderLeftColor = accent == 0 ? RemasteredAccent : accent == 1 ? ClassicAccent : PinnedAccent;
            }
            _until = now + DurationSeconds;
            SetShown(true);
        }

        /// <summary>Hides the toast once its timer runs out. Zero allocation on every frame.</summary>
        internal void Tick(double now)
        {
            if (!_shown || now < _until) return;
            _until = 0;
            SetShown(false);
        }

        private void SetShown(bool show)
        {
            if (_shown == show) return;
            _shown = show;
            var at = show ? OnScreen : OffScreen;
            if (_box.style.translate.value.x.value != at.x.value) _box.style.translate = at;
        }
    }
}
