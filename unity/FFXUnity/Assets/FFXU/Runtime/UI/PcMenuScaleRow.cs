// FFXU (lane B273 ui-scale, lane B280 ui-scale-2, lane B505 slider-control): Settings › Interface "Interface scale" as
// a logarithmic slider over the window's own range, on the shared PcMenuSlider; the knob and the value follow a drag
// and the size applies on the release (lane B395), with a Reset to 100%.
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One line: the name, a slider over <see cref="InterfaceScale.ToPosition(float)"/> (log scale from the window's
    /// floor to its top), the value and a "100%" reset button. Left/Right, the pad and the wheel step one stop of
    /// <see cref="InterfaceScale.Step(float, int)"/>, applied at once. A drag snaps to the stops (lane B280, B273
    /// follow-up 2, lane B395): the knob and the value follow each stop as it is reached, and the size itself applies
    /// only when the drag ends. A click anywhere on the track sets the value there and starts a drag; Ctrl+click (or a
    /// click on the value) opens the value field, and Enter applies the typed percent once (a release rule row).
    /// A new size is a relayout of the whole panel (about 34 ms of UI Toolkit work at 1080p even with every view
    /// hidden, 50 ms with the Esc menu up), so applying each stop as the pointer passes it was a hitch per stop.
    /// Applying on a rest did the same harm another way (owner report 2026-12-15_1801): the relayout moved and resized
    /// the track under the pointer, the next move took another stop, and the next rest applied that. A slider whose
    /// change rescales the layout applies on release. The slider still reads the pointer against the track's place on
    /// the screen when the press started (in screen pixels), so the same pointer spot is the same stop for the whole
    /// drag.
    /// </summary>
    internal sealed class PcMenuScaleRow
    {
        internal readonly VisualElement Root;
        private readonly PcMenuSlider _slider;
        private readonly Label _value;
        private readonly Button _reset;
        private readonly Func<float> _read;
        private readonly Action<float> _write;
        private int _w = -1, _h = -1;
        // the stop a held drag shows (knob, value), NaN when none. Lane B395: it is applied only on release.
        private float _stop = float.NaN;
        // a held press: the slider's own drag sets it through Dragged; PressForTest sets it for tests and the bench.
        private bool _pressed;
        internal string Name { get; }
        internal string ValueText => _value.text;
        internal float Position => _slider.Position;
        internal bool Dragging => _pressed;
        internal Button ResetButton => _reset;
        internal PcMenuSlider Slider => _slider;
        /// <summary>The bench and tests: a held button, as the mouse's (<see cref="Tick"/>), until the
        /// release.</summary>
        internal bool HoldForTest { get; set; }

        /// <param name="write">Receives the snapped setting; the caller applies it to the UI at once.</param>
        internal PcMenuScaleRow(VisualElement parent, string name, Func<float> read, Action<float> write)
        {
            Name = name; _read = read; _write = write;
            Root = new VisualElement { name = "scale-" + name.ToLowerInvariant().Replace(' ', '-') };
            Root.AddToClassList("pc-setting");
            Root.AddToClassList("pc-audio-row");
            var label = new Label(name) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList("pc-audio-name");
            Root.Add(label);
            _slider = new PcMenuSlider();
            _slider.AddToClassList("pc-audio-slider");
            _slider.Dragged = Dragged;
            _slider.Released = Release;
            _slider.ReadEntryText = () => InterfaceScale.Percent(InterfaceScale.Shown(_read()));
            _slider.CommitEntryText = CommitEntryText;
            _slider.CancelledEntry = Refresh;
            Root.Add(_slider);
            _value = new Label { enableRichText = false };
            _value.AddToClassList("pc-audio-value");
            Root.Add(_value);
            _slider.BindValueLabel(_value);
            _reset = new Button(Reset) { text = "100%", tooltip = "Reset to 100%", focusable = false };
            _reset.AddToClassList("pc-scale-reset");
            Root.Add(_reset);
            Root.RegisterCallback<WheelEvent>(e =>
            {
                int d = PcMenuAudioRow.WheelStep(e.delta.y);
                if (d != 0) { Step(d); e.StopPropagation(); }
            });
            FfxuKeys.DisableFocusRecursive(Root);
            parent.Add(Root);
            Refresh();
        }

        /// <summary>Left/Right on the keyboard or pad (and the wheel): the next stop, applied at once.</summary>
        internal void Step(int direction)
        {
            if (direction == 0) return;
            Apply(InterfaceScale.Step(_read(), direction));
        }

        /// <summary>The "100%" button (and confirm on the row): back to 100%, as far as the window allows.</summary>
        internal void Reset() => Apply(InterfaceScale.Default);

        /// <summary>Enter in the value field: the typed percent (or factor, <see cref="InterfaceScale.Parse"/>) applies
        /// once - this row's rule is release or Enter, never a live apply. Text the row cannot parse leaves the value
        /// as it was.</summary>
        private void CommitEntryText(string text)
        {
            float? setting = InterfaceScale.Parse(text);
            if (setting == null) { Refresh(); return; }
            Apply(setting.Value);
        }

        /// <summary>A slider move to <paramref name="position"/> (0..1), as a drag does: snapped to a stop. A held drag
        /// shows the stop (knob, value) and applies it only when it ends; a move without a press applies it at once.
        /// A move within the stop shown costs nothing.</summary>
        internal void Dragged(float position)
        {
            if (_slider.Pressed) _pressed = true; // a drag through the slider is a held press
            float setting = InterfaceScale.SnapPosition(position);
            _slider.SetPosition(InterfaceScale.ToPosition(setting)); // the knob sits on the stop
            if (!_pressed) { if (!Same(setting, InterfaceScale.Shown(_read()))) Apply(setting); return; }
            if (Same(setting, ShownStop)) return; // the same stop: nothing to do
            _stop = setting;
            Ui.Text(_value, Label(setting));
            SetResetEnabled(setting);
        }

        /// <summary>The stop the row shows: a held drag's, else the setting as drawn.</summary>
        private float ShownStop => float.IsNaN(_stop) ? InterfaceScale.Shown(_read()) : _stop;
        /// <summary>A held drag shows a stop the UI does not have yet.</summary>
        internal bool Pending => !float.IsNaN(_stop) && !Same(_stop, InterfaceScale.Shown(_read()));
        private static bool Same(float a, float b) => Mathf.Abs(a - b) < 1e-4f;

        /// <summary>EditMode tests and the bench: a press held on the slider (as a pointer down does), so
        /// <see cref="Dragged"/> is a drag's move.</summary>
        internal void PressForTest() => _pressed = true;

        /// <summary>The pointer let go (or was lost, or the menu closed): the UI takes the stop the drag ended
        /// on.</summary>
        internal void Release()
        {
            if (!_pressed && !_slider.Pressed) return;
            bool viaSlider = _slider.Pressed;
            _pressed = false; HoldForTest = false;
            if (viaSlider) _slider.Release(); // calls back here once; the guard above ends the nesting
            if (Pending) _write(_stop);
            _stop = float.NaN;
            Refresh();
        }

        /// <summary>Per open frame: a release the slider never saw (the pointer left the window) still ends the drag;
        /// a window resize (a new floor and top) moves the knob. A held drag never applies here (lane B395): the size
        /// waits for the release, so the track never moves from under the pointer.</summary>
        internal void Tick(bool buttonHeld, double now)
        {
            if (_pressed && !buttonHeld && !HoldForTest) Release();
            _slider.HoldForTest = HoldForTest;
            _slider.Tick(buttonHeld);
            if (InterfaceScale.Width != _w || InterfaceScale.Height != _h) Refresh();
        }

        internal void Refresh()
        {
            _w = InterfaceScale.Width; _h = InterfaceScale.Height;
            float setting = _pressed ? ShownStop : _read(); // a held drag shows its stop
            if (!_pressed) _slider.SetPosition(InterfaceScale.ToPosition(setting));
            Ui.Text(_value, Label(setting));
            SetResetEnabled(setting);
        }

        private void SetResetEnabled(float setting)
        {
            bool atDefault = Same(InterfaceScale.Shown(setting), InterfaceScale.Shown(InterfaceScale.Default));
            if (_reset.enabledSelf == atDefault) _reset.SetEnabled(!atDefault);
        }

        private void Apply(float setting)
        {
            _write(setting);
            Refresh();
        }

        /// <summary>Where on the track (0..1) a pointer at screen x <paramref name="x"/> is: the shared slider's rule
        /// (kept here for the tests and callers of the old static).</summary>
        internal static float TrackPosition(float x, float left, float width) =>
            PcMenuSlider.PositionAt(x, left, width);

        /// <summary>The pointer's screen x for a move: the device's own when there is a pointer device, else the
        /// event's panel x in screen pixels (the shared slider's rule).</summary>
        internal static float ScreenX(float eventX, float pixelsPerUnit, bool hasDevice, float deviceX) =>
            PcMenuSlider.ScreenX(eventX, pixelsPerUnit, hasDevice, deviceX);

        /// <summary>The setting the window draws ("80%"). A stored setting outside this window's range (kept in the
        /// file for another window) reads as what is drawn: the row never shows a size the window can't.</summary>
        internal static string Label(float setting, int width, int height) =>
            InterfaceScale.Percent(InterfaceScale.Shown(setting, width, height));

        internal static string Label(float setting) => Label(setting, InterfaceScale.Width, InterfaceScale.Height);

        internal void Select(bool selected) => Root.EnableInClassList("ui-row-selected", selected);
    }
}
