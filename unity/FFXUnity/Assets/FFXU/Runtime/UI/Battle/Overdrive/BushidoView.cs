#nullable enable
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// Auron's Bushido (lane B28): the button sequence the game asks for, drawn by FFXU from the game's window record
    /// (<see cref="OverdriveWindow"/>): each button, the ones pressed so far lit, the next one marked, and the time the
    /// game shows. The game reads each press at its own frame (a wrong one sends it back to the start) and applies the
    /// result; this only shows it. Built once; a render sets classes and text only when they change.
    /// </summary>
    internal sealed class BushidoView
    {
        private readonly VisualElement _root, _row;
        private readonly Label _time, _hint;
        private int _glyphs = -1;
        private readonly Label[] _keys = new Label[OverdriveWindow.Sequence];
        private int _count = -1, _done = -1;
        // int.MinValue until the first draw, so a pad already connected is not treated as one that just appeared
        private int _padId = int.MinValue, _keyId = int.MinValue;
        private Text.PromptDevice _device;
        private short _state = -1;
        private int _timeShown = -1;
        internal bool Visible { get; private set; }
        /// <summary>For the checks: the buttons drawn lit.</summary>
        internal int DoneShown => _done;
        internal int CountShown => _count;
        internal VisualElement Root => _root;
        /// <summary>The prompt drawn for button <paramref name="index"/> (the checks).</summary>
        internal string KeyText(int index) => (uint)index < (uint)_keys.Length ? _keys[index].text : "";

        /// <summary>Lane B67: the look's colours (<c>.od-classic</c>), switched live.</summary>
        internal void SetClassic(bool classic) => _root.EnableInClassList("od-classic", classic);

        internal BushidoView(VisualElement parent, bool classic)
        {
            _root = new VisualElement { name = "od-bushido", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("od-panel");
            _root.EnableInClassList("od-classic", classic);
            parent.Add(_root);
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("od-head");
            _root.Add(head);
            Ui.Label(head, "od-title", "Bushido");
            _time = Ui.Label(head, "od-time");
            _row = new VisualElement { pickingMode = PickingMode.Ignore };
            _row.AddToClassList("od-keys");
            _root.Add(_row);
            for (int i = 0; i < _keys.Length; i++)
            {
                _keys[i] = Ui.Label(_row, "od-key");
                Ui.Show(_keys[i], false);
            }
            _hint = Ui.Label(_root, "od-hint", "Press the buttons in order");
            Ui.Show(_root, false);
        }

        internal void Render(OverdriveWindow w) => Render(w, ReadClock());

        /// <summary>The checks name the device. A screen reads the pad and the keys through the gate.</summary>
        internal void RenderForTest(OverdriveWindow w, in PromptClock clock) => Render(w, clock);

        /// <summary>What is current this frame: identities, and a press Render sees before <c>ButtonGlyphs.Observe</c>.</summary>
        internal readonly struct PromptClock
        {
            internal readonly int PadId, KeyId;
            internal readonly bool PadPressed, KeyPressed, PlayStation;
            internal readonly Text.PromptDevice Fallback;
            internal PromptClock(int padId, int keyId, bool padPressed, bool keyPressed, bool playStation, Text.PromptDevice fallback)
            {
                PadId = padId;
                KeyId = keyId;
                PadPressed = padPressed;
                KeyPressed = keyPressed;
                PlayStation = playStation;
                Fallback = fallback;
            }
        }

        private static PromptClock ReadClock()
        {
            // UBC-8: identities still move when a pad or the keyboard becomes current, so prompts rebuild mid-window.
            // The gate (not the devices themselves) is what a screen may read.
            var pad = FfxuKeys.ScreenPad();
            var keys = FfxuKeys.ScreenKeyboard();
            return new PromptClock(pad?.deviceId ?? -1, keys?.deviceId ?? -1,
                pad != null && GameInput.PressedPad(pad) != 0,
                keys != null && keys.anyKey.wasPressedThisFrame,
                pad is UnityEngine.InputSystem.DualShock.DualShockGamepad, Text.ButtonGlyphs.Current);
        }

        /// <summary>
        /// The device the prompts should name. A press this frame wins (the window is drawn before
        /// <c>ButtonGlyphs.Observe</c> bumps <c>Version</c>). A pad that became current after the prompts were drawn
        /// wins over a stale fallback: connecting a pad does not change <c>Version</c>.
        /// </summary>
        internal static Text.PromptDevice PromptDeviceNow(in PromptClock now, int drawnPadId, Text.PromptDevice drawnDevice, bool glyphsChanged)
        {
            if (now.PadPressed && now.PadId >= 0)
                return now.PlayStation ? Text.PromptDevice.PlayStation : Text.PromptDevice.Xbox;
            if (now.KeyPressed) return Text.PromptDevice.Keyboard;
            // a pad connected, swapped or unplugged after the prompts were drawn (Version does not move for that)
            if (now.PadId != drawnPadId && drawnPadId != int.MinValue)
                return now.PadId < 0 ? Text.PromptDevice.Keyboard
                    : now.PlayStation ? Text.PromptDevice.PlayStation : Text.PromptDevice.Xbox;
            // first draw, or Observe has moved the device since: follow the bindings. Otherwise keep what we drew,
            // so a pad that appeared does not fall back to a stale keyboard on the next frame.
            if (drawnPadId == int.MinValue || glyphsChanged) return now.Fallback;
            return drawnDevice;
        }

        /// <summary>Prompts are stale when the sequence, the bindings, or the current device's identity changes.</summary>
        internal static bool PromptsStale(int count, int drawnCount, int glyphs, int drawnGlyphs,
            int padId, int drawnPadId, int keyId, int drawnKeyId, Text.PromptDevice device, Text.PromptDevice drawnDevice) =>
            count != drawnCount || glyphs != drawnGlyphs || padId != drawnPadId || keyId != drawnKeyId || device != drawnDevice;

        private static string PromptFor(ushort bits, Text.PromptDevice device) =>
            OverdriveWindow.ButtonOf(bits) is { } button ? Text.ButtonGlyphs.Label(button, device) : OverdriveWindow.ButtonName(bits);

        private void Render(OverdriveWindow w, in PromptClock clock)
        {
            bool show = w.Kind == OverdriveWindow.Bushido && w.State >= 3 && w.State < OverdriveWindow.Last && w.ButtonCount > 0;
            Visible = show;
            Ui.Show(_root, show);
            if (!show) { _state = -1; _count = _done = -1; _padId = _keyId = int.MinValue; return; }
            // the prompts are the device's own (the bound key, or the pad's button). Version misses a pad connected
            // after the window opened, and a press this frame (Render runs before Observe).
            int glyphs = Text.ButtonGlyphs.Version;
            var device = PromptDeviceNow(clock, _padId, _device, glyphs != _glyphs);
            if (PromptsStale(w.ButtonCount, _count, glyphs, _glyphs, clock.PadId, _padId, clock.KeyId, _keyId, device, _device))
            {
                _count = w.ButtonCount;
                _glyphs = glyphs;
                _padId = clock.PadId;
                _keyId = clock.KeyId;
                _device = device;
                for (int i = 0; i < _keys.Length; i++)
                {
                    Ui.Show(_keys[i], i < _count);
                    if (i < _count) Ui.Text(_keys[i], PromptFor(w.Buttons[i], device));
                }
                _done = -1;
            }
            bool hit = w.Result == 1 || w.State == OverdriveWindow.Hit || w.State == OverdriveWindow.HitScene;
            int done = hit ? _count : System.Math.Max(0, System.Math.Min(_count, (int)w.ButtonsDone));
            if (done != _done)
            {
                _done = done;
                for (int i = 0; i < _count; i++)
                {
                    _keys[i].EnableInClassList("od-key-done", i < done);
                    _keys[i].EnableInClassList("od-key-next", i == done);
                }
            }
            if (w.State != _state)
            {
                _state = w.State;
                bool up = w.State == OverdriveWindow.TimeUp || w.State >= OverdriveWindow.Closing && w.Result == 0;
                _root.EnableInClassList("od-hit", hit);
                _root.EnableInClassList("od-missed", up);
                Ui.Text(_hint, hit ? "Complete!" : up ? "Time's up" : "Press the buttons in order");
            }
            // the game's own shown time (its hundredths flicker by design), formatted only when it changes
            int time = w.ShownHundredths;
            if (time != _timeShown) { _timeShown = time; Ui.Text(_time, OverdriveWindow.TimeText(time)); }
        }
    }
}
