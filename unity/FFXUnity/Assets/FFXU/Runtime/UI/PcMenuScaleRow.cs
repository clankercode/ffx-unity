// FFXU (lane B273 ui-scale, lane B280 ui-scale-2): Settings › Interface "Interface scale" as a logarithmic slider over
// the window's own range, live while dragging, with a Reset to 100%.
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One line: the name, a slider over <see cref="InterfaceScale.ToPosition(float)"/> (log scale from the window's
    /// floor to its top), the value and a "100%" reset button. Left/Right, the pad and the wheel step one stop of
    /// <see cref="InterfaceScale.Step(float, int)"/>. A drag snaps to the stops and the UI takes each new stop at once
    /// (lane B280, B273 follow-up 2). The new size moves and resizes the track under the pointer, so the row reads the
    /// pointer itself against the track's place on the screen when the press started (in screen pixels, which the new
    /// size does not change): the same pointer spot is the same stop for the whole drag, and the size never swings
    /// between two stops. A change of stop costs one panel relayout; a move within a stop costs nothing.
    /// </summary>
    internal sealed class PcMenuScaleRow
    {
        internal readonly VisualElement Root;
        private readonly Slider _slider;
        private readonly Label _value;
        private readonly Button _reset;
        private readonly Func<float> _read;
        private readonly Action<float> _write;
        private int _w = -1, _h = -1;
        private bool _pressed;
        internal string Name { get; }
        internal string ValueText => _value.text;
        internal float Position => _slider.value;
        internal bool Dragging => _pressed;
        internal Button ResetButton => _reset;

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
            // The slider only draws; the row owns the pointer (see the class notes): the slider's own drag would read the
            // pointer against a track that the new size has just moved, and swing between two stops.
            _slider = new Slider(0, 1) { pageSize = 0, focusable = false };
            _slider.AddToClassList("pc-audio-slider");
            _slider.RegisterCallback<PointerDownEvent>(OnDown, TrickleDown.TrickleDown);
            _slider.RegisterCallback<PointerMoveEvent>(OnMove, TrickleDown.TrickleDown);
            _slider.RegisterCallback<PointerUpEvent>(OnUp, TrickleDown.TrickleDown);
            _slider.RegisterCallback<PointerCaptureOutEvent>(_ => Release());
            Root.Add(_slider);
            _value = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
            _value.AddToClassList("pc-audio-value");
            Root.Add(_value);
            _reset = new Button(Reset) { text = "100%", tooltip = "Reset to 100%", focusable = false };
            _reset.AddToClassList("pc-scale-reset");
            Root.Add(_reset);
            Root.RegisterCallback<WheelEvent>(e => { int d = PcMenuAudioRow.WheelStep(e.delta.y); if (d != 0) { Step(d); e.StopPropagation(); } });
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

        /// <summary>The reset button (or R on the row): back to 100%, as far as the window allows.</summary>
        internal void Reset() => Apply(InterfaceScale.Default);

        // ---- the pointer: the track's place on the screen is taken when the press starts and kept for the drag ----
        private float _trackLeft, _trackWidth, _pixelsPerUnit = 1f;
        private int _pointer = -1;

        private void OnDown(PointerDownEvent e)
        {
            e.StopImmediatePropagation();
            if (e.button != 0 || _pointer >= 0) return;
            var track = _slider.Q(className: BaseSlider<float>.dragContainerUssClassName) ?? _slider;
            Rect r = track.worldBound;
            if (!(r.width > 1f)) return;
            _pixelsPerUnit = ScreenPixelsPerUnit(_slider);
            _trackLeft = r.xMin * _pixelsPerUnit; _trackWidth = r.width * _pixelsPerUnit;
            _pointer = e.pointerId; _pressed = true;
            _slider.CapturePointer(e.pointerId);
            Dragged(TrackPosition(e.position.x * _pixelsPerUnit, _trackLeft, _trackWidth));
        }

        private void OnMove(PointerMoveEvent e)
        {
            if (e.pointerId != _pointer) return;
            e.StopImmediatePropagation();
            // the event's position is in panel units, which a new size changes under the pointer: the pointer's screen x
            // (the Input System's, a full-window panel's pixels) is read instead, the units' own only without a pointer
            var pointer = UnityEngine.InputSystem.Pointer.current;
            float x = pointer != null ? pointer.position.ReadValue().x : e.position.x * ScreenPixelsPerUnit(_slider);
            Dragged(TrackPosition(x, _trackLeft, _trackWidth));
        }

        private void OnUp(PointerUpEvent e)
        {
            if (e.pointerId != _pointer) return;
            e.StopImmediatePropagation();
            if (_slider.HasPointerCapture(e.pointerId)) _slider.ReleasePointer(e.pointerId);
            Release();
        }

        /// <summary>Where on the track (0..1) a pointer at screen x <paramref name="x"/> is, for a track that starts at
        /// <paramref name="left"/> and is <paramref name="width"/> screen pixels wide.</summary>
        internal static float TrackPosition(float x, float left, float width) =>
            width > 0f ? Mathf.Clamp01((x - left) / width) : 0f;

        /// <summary>Screen pixels per panel unit for the panel <paramref name="element"/> is in (1 outside a panel).</summary>
        private static float ScreenPixelsPerUnit(VisualElement element)
        {
            var root = element.panel?.visualTree;
            float w = root != null ? root.layout.width : 0f;
            return w > 1f && !float.IsNaN(w) ? Screen.width / w : 1f;
        }

        /// <summary>A slider move to <paramref name="position"/> (0..1), as a drag does: snapped and applied at once when
        /// it reaches another stop.</summary>
        internal void Dragged(float position)
        {
            float setting = InterfaceScale.SnapPosition(position);
            _slider.SetValueWithoutNotify(InterfaceScale.ToPosition(setting)); // the knob sits on the stop
            if (Mathf.Abs(setting - InterfaceScale.Shown(_read())) < 1e-4f) return; // the same stop: nothing to do
            _write(setting);
            Ui.Text(_value, Label(setting));
            SetResetEnabled(setting);
        }

        /// <summary>The pointer let go (or was lost): the knob goes to the stop the drag ended on.</summary>
        /// <summary>EditMode tests: a press held on the slider (as a pointer down does), so <see cref="Dragged"/> is a
        /// drag's move.</summary>
        internal void PressForTest() => _pressed = true;

        internal void Release()
        {
            if (!_pressed) return;
            if (_pointer >= 0 && _slider.HasPointerCapture(_pointer)) _slider.ReleasePointer(_pointer);
            _pressed = false; _pointer = -1;
            Refresh();
        }

        /// <summary>Per open frame: a release the slider never saw (the pointer left the window) still ends the drag, and a
        /// window resize (a new floor and top) moves the knob.</summary>
        internal void Tick(bool buttonHeld)
        {
            if (_pressed && !buttonHeld) Release();
            if (InterfaceScale.Width != _w || InterfaceScale.Height != _h) Refresh();
        }

        internal void Refresh()
        {
            _w = InterfaceScale.Width; _h = InterfaceScale.Height;
            float setting = _read();
            if (!_pressed) _slider.SetValueWithoutNotify(InterfaceScale.ToPosition(setting));
            Ui.Text(_value, Label(setting));
            SetResetEnabled(setting);
        }

        private void SetResetEnabled(float setting)
        {
            bool atDefault = Mathf.Abs(InterfaceScale.Shown(setting) - InterfaceScale.Shown(InterfaceScale.Default)) < 1e-4f;
            if (_reset.enabledSelf == atDefault) _reset.SetEnabled(!atDefault);
        }

        private void Apply(float setting)
        {
            _write(setting);
            Refresh();
        }

        /// <summary>The setting the window draws ("80%"). A stored setting outside this window's range (kept in the
        /// file for another window) reads as what is drawn: the row never shows a size the window can't.</summary>
        internal static string Label(float setting, int width, int height) =>
            InterfaceScale.Percent(InterfaceScale.Shown(setting, width, height));

        internal static string Label(float setting) => Label(setting, InterfaceScale.Width, InterfaceScale.Height);

        internal void Select(bool selected) => Root.EnableInClassList("ui-row-selected", selected);
    }
}
