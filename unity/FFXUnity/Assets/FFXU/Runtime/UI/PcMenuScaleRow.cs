// FFXU (lane B273 ui-scale, lane B280 ui-scale-2): Settings › Interface "Interface scale" as a logarithmic slider over
// the window's own range, followed live while dragging, with a Reset to 100%.
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One line: the name, a slider over <see cref="InterfaceScale.ToPosition(float)"/> (log scale from the window's
    /// floor to its top), the value and a "100%" reset button. Left/Right, the pad and the wheel step one stop of
    /// <see cref="InterfaceScale.Step(float, int)"/>, applied at once. A drag snaps to the stops (lane B280, B273
    /// follow-up 2): the knob and the value follow each stop as it is reached, and the size itself applies when the
    /// drag rests on a stop (<see cref="RestSeconds"/>) and when it ends.
    /// A new size is a relayout of the whole panel (about 34 ms of UI Toolkit work at 1080p even with every view
    /// hidden, 50 ms with the Esc menu up), so applying each stop as the pointer passes it was a hitch per stop.
    /// The new size moves and resizes the track under the pointer, so the row reads the pointer itself against the
    /// track's place on the screen when the press started (in screen pixels, which the new size does not change): the
    /// same pointer spot is the same stop for the whole drag, and the size never swings between two stops.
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
        /// <summary>How long a held drag stays on one stop before the UI takes it (lane B280).</summary>
        internal const double RestSeconds = 0.2;
        // the stop a held drag shows (knob, value, preview), NaN when none; it moved this frame; when it last moved
        private float _stop = float.NaN;
        private bool _moved;
        private double _movedAt;
        internal string Name { get; }
        internal string ValueText => _value.text;
        internal float Position => _slider.value;
        internal bool Dragging => _pressed;
        internal Button ResetButton => _reset;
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
            // The slider only draws; the row owns the pointer (see the class notes): the slider's own drag would read
            // the pointer against a track that the new size has just moved, and swing between two stops.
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

        // ---- the pointer: the track's place on the screen is taken when the press starts and kept for the drag ----
        private float _trackLeft, _trackWidth, _pixelsPerUnit = 1f;
        private int _pointer = -1;
        private bool _retake;

        private void OnDown(PointerDownEvent e)
        {
            e.StopImmediatePropagation();
            if (e.button != 0 || _pointer >= 0 || !TakeTrack()) return;
            _pointer = e.pointerId; _pressed = true;
            _slider.CapturePointer(e.pointerId);
            Dragged(TrackPosition(e.position.x * _pixelsPerUnit, _trackLeft, _trackWidth));
        }

        /// <summary>Takes the track's place on the screen (screen pixels) as it is laid out now: the span the knob's
        /// centre travels, the track less the knob's width. False when it is not laid out.</summary>
        private bool TakeTrack()
        {
            var track = _slider.Q(className: BaseSlider<float>.dragContainerUssClassName) ?? _slider;
            Rect r = track.worldBound;
            float knob = _slider.Q(className: BaseSlider<float>.draggerUssClassName)?.worldBound.width ?? 0f;
            if (!(knob >= 0f) || knob >= r.width) knob = 0f;
            if (!(r.width - knob > 1f)) return false;
            _pixelsPerUnit = ScreenPixelsPerUnit(_slider);
            _trackLeft = (r.xMin + knob / 2f) * _pixelsPerUnit; _trackWidth = (r.width - knob) * _pixelsPerUnit;
            return true;
        }

        private void OnMove(PointerMoveEvent e)
        {
            if (e.pointerId != _pointer) return;
            e.StopImmediatePropagation();
            // a stop applied while held moved the track: the next move reads it where it is now, so the knob stays
            // under the pointer (the track holds still between applies, so the stop under the pointer never swings)
            if (_retake) { _retake = false; TakeTrack(); }
            var pointer = UnityEngine.InputSystem.Pointer.current;
            float deviceX = pointer?.position.ReadValue().x ?? 0f;
            float x = ScreenX(e.position.x, ScreenPixelsPerUnit(_slider), pointer != null, deviceX);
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

        /// <summary>The pointer's screen x for a move: the event's position is in panel units, which a new size changes
        /// under the pointer, so the device's own (the Input System's, a full-window panel's pixels) is read; the
        /// event's only when there is no pointer device.</summary>
        internal static float ScreenX(float eventX, float pixelsPerUnit, bool hasDevice, float deviceX) =>
            hasDevice ? deviceX : eventX * pixelsPerUnit;

        /// <summary>Screen pixels per panel unit for the panel <paramref name="element"/> is in (1 outside a
        /// panel).</summary>
        private static float ScreenPixelsPerUnit(VisualElement element)
        {
            var root = element.panel?.visualTree;
            float w = root != null ? root.layout.width : 0f;
            return w > 1f && !float.IsNaN(w) ? Screen.width / w : 1f;
        }

        /// <summary>A slider move to <paramref name="position"/> (0..1), as a drag does: snapped to a stop. A held drag
        /// shows the stop (knob, value) and applies it when it rests or ends; a move without a press applies
        /// it at once. A move within the stop shown costs nothing.</summary>
        internal void Dragged(float position)
        {
            float setting = InterfaceScale.SnapPosition(position);
            _slider.SetValueWithoutNotify(InterfaceScale.ToPosition(setting)); // the knob sits on the stop
            if (!_pressed) { if (!Same(setting, InterfaceScale.Shown(_read()))) Apply(setting); return; }
            if (Same(setting, ShownStop)) return; // the same stop: nothing to do
            _stop = setting; _moved = true;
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
            if (!_pressed) return;
            if (_pointer >= 0 && _slider.HasPointerCapture(_pointer)) _slider.ReleasePointer(_pointer);
            _pressed = false; _pointer = -1; HoldForTest = false; _retake = false;
            if (Pending) _write(_stop);
            _stop = float.NaN; _moved = false;
            Refresh();
        }

        /// <summary>Per open frame: a held drag that rested <see cref="RestSeconds"/> on a stop applies it; a release
        /// the slider never saw (the pointer left the window) still ends the drag; a window resize (a new floor and
        /// top) moves the knob.</summary>
        internal void Tick(bool buttonHeld, double now)
        {
            if (_pressed && !buttonHeld && !HoldForTest) Release();
            else if (_pressed)
            {
                if (_moved) { _moved = false; _movedAt = now; }
                // rested: one relayout
                else if (Pending && now - _movedAt >= RestSeconds) { _write(_stop); _retake = true; }
            }
            if (InterfaceScale.Width != _w || InterfaceScale.Height != _h) Refresh();
        }

        internal void Refresh()
        {
            _w = InterfaceScale.Width; _h = InterfaceScale.Height;
            float setting = _pressed ? ShownStop : _read(); // a held drag shows its stop
            if (!_pressed) _slider.SetValueWithoutNotify(InterfaceScale.ToPosition(setting));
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

        /// <summary>The setting the window draws ("80%"). A stored setting outside this window's range (kept in the
        /// file for another window) reads as what is drawn: the row never shows a size the window can't.</summary>
        internal static string Label(float setting, int width, int height) =>
            InterfaceScale.Percent(InterfaceScale.Shown(setting, width, height));

        internal static string Label(float setting) => Label(setting, InterfaceScale.Width, InterfaceScale.Height);

        internal void Select(bool selected) => Root.EnableInClassList("ui-row-selected", selected);
    }
}
