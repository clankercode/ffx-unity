// FFXU (lane B497, free-cam-keys): the free camera's persistent toasts: the game held in Free, the battle camera's controls.
#nullable enable
using FFXU.Runtime.Cameras;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// A warning that stays while it holds, top-centred under the F7 look toast: "[P] Game paused: P lets it run on"
    /// while the Free camera holds the game (F's pause in the field, or P's in the field or a battle), and "[F] Battle free camera controls on: F to turn off" while a
    /// battle's free camera has the mouse and keys. The key is drawn as a key cap (the look toast's), as bound now: a
    /// rebind on Settings › Controls (or <c>--bind</c>) shows at the next frame. The lines are built only when the
    /// bindings change (<see cref="FfxuKeys.Version"/>); hidden off-screen by translate on a
    /// <see cref="UsageHints.DynamicTransform"/> element, so a frame that shows it or keeps it hidden allocates nothing.
    /// </summary>
    internal sealed class FreeCamToast
    {
        private static readonly Translate OnScreen = new Translate(0, 0), OffScreen = new Translate(-100000, 0);
        private static readonly Color PausedAccent = new Color32(243, 199, 135, 255);
        private static readonly Color BattleAccent = new Color32(132, 200, 186, 255);

        private readonly VisualElement _host, _box;
        private readonly Label _key, _text;
        private int _shown = CameraModes.ToastNone;
        private int _version = -1;
        private string _pausedKey = "", _pausedText = "", _battleKey = "", _battleText = "";

        internal FreeCamToast(VisualElement parent)
        {
            _host = new VisualElement { name = "free-cam-toast-host", pickingMode = PickingMode.Ignore };
            _host.AddToClassList("look-toast-host");
            _host.AddToClassList("free-cam-toast-host");
            parent.Add(_host);
            _box = new VisualElement { name = "free-cam-toast", pickingMode = PickingMode.Ignore };
            _box.AddToClassList("look-toast");
            _box.usageHints = UsageHints.DynamicTransform | UsageHints.DynamicColor;
            _host.Add(_box);
            _key = Ui.Label(_box, "look-toast-key");
            _text = Ui.Label(_box, "look-toast-text");
            _box.style.translate = OffScreen;
        }

        /// <summary>The lines for the keys bound now (the key's name, the line), for the toast and the checks.</summary>
        internal static (string Key, string Text) Line(int toast, string freeKey, string pauseKey) => toast switch
        {
            CameraModes.ToastPaused => (pauseKey, "Game paused: " + pauseKey + " lets it run on"),
            CameraModes.ToastBattleControl => (freeKey, "Battle free camera controls on: " + freeKey + " to turn off"),
            _ => ("", ""),
        };

        internal int Shown => _shown;
        internal string Key => _shown != CameraModes.ToastNone ? _key.text : "";
        internal string Text => _shown != CameraModes.ToastNone ? _text.text : "";
        internal Rect Bounds => _box.worldBound;

        /// <summary>Every frame: shows <paramref name="toast"/> (<see cref="CameraModes.Toast"/>) or hides it.</summary>
        internal void Tick(int toast)
        {
            if (toast != CameraModes.ToastNone && _version != FfxuKeys.Version)
            {
                // the bindings changed (or the first show): the two lines again, once
                _version = FfxuKeys.Version;
                string f = FfxuKeys.KeyName(FfxuKeys.KeyOf(FfxuAction.FreeCamera));
                string p = FfxuKeys.KeyName(FfxuKeys.KeyOf(FfxuAction.PauseGame));
                (_pausedKey, _pausedText) = Line(CameraModes.ToastPaused, f, p);
                (_battleKey, _battleText) = Line(CameraModes.ToastBattleControl, f, p);
                _shown = -1; // the text again below
            }
            if (toast == _shown) return;
            _shown = toast;
            if (toast != CameraModes.ToastNone)
            {
                bool paused = toast == CameraModes.ToastPaused;
                Ui.Text(_key, paused ? _pausedKey : _battleKey);
                Ui.Text(_text, paused ? _pausedText : _battleText);
                _box.style.borderLeftColor = paused ? PausedAccent : BattleAccent;
            }
            var at = toast != CameraModes.ToastNone ? OnScreen : OffScreen;
            if (_box.style.translate.value.x.value != at.x.value) _box.style.translate = at;
        }
    }
}
