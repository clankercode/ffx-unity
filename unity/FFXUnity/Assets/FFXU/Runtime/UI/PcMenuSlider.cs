// FFXU (lane B505 slider-control; lane B540, real sliders): one shared slider for every Settings slider (Audio rows,
// Interface scale, Subtitle size). A click anywhere on the track sets the value there and starts a drag; the handle is
// an 18 px round knob centred on a 10 px track, with a hit area the row's height (42 px); the filled part ends at the
// handle's centre. The stylesheet (pc-menu.uss, .pc-slider*) draws it.
// Ctrl+click (or Cmd+click) opens a small value field in place, as does a click on the row's value label; Enter applies
// and Esc cancels (the row parses, clamps and snaps the text). Left/Right, the pad and the wheel stay the rows' own.
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The shared Settings slider. It owns the drawing (track, fill, knob), the pointer (a press anywhere takes the
    /// track's place on the screen, so a layout change mid-drag does not move the stop under the pointer, and a move
    /// reads the pointer device's own screen x), the drag state (including the lost-release tick) and the inline value
    /// entry field. The row owns what a position means: <see cref="Dragged"/> receives every pointer position (0..1),
    /// <see cref="Released"/> the end of a press, and <see cref="ReadEntryText"/>/<see cref="CommitEntryText"/> the
    /// value text and its parsing. It never allocates while moving.
    /// </summary>
    internal sealed class PcMenuSlider : VisualElement
    {
        /// <summary>The handle's width and diameter; its hit area is the row's full height.</summary>
        internal const float KnobSize = 18f;
        /// <summary>The track's height (the stylesheet's <c>.pc-slider-track</c> height).</summary>
        internal const float TrackHeight = 10f;
        /// <summary>The track's border (the stylesheet's <c>.pc-slider-track</c> border-width): the fill is drawn
        /// inside it, so it ends at the handle's centre.</summary>
        internal const float TrackBorder = 1f;

        private readonly VisualElement _track;
        private readonly VisualElement _fill;
        private readonly VisualElement _knob;
        private readonly VisualElement _knobDot;
        private TextField _entry;
        private Label _valueLabel;
        // Review of lane B505: the one slider whose value field is open (Enter and Esc apply to it alone); a second
        // field, or a press on another slider, cancels it first.
        private static PcMenuSlider _openEntry;

        private float _position;
        private int _pointer = -1;
        private bool _pressed;
        private bool _editing;
        private float _travelPx = -1f;
        // The track's place on the screen (screen pixels) as the press found it; kept for the drag's whole length.
        private float _trackLeft, _trackWidth, _pixelsPerUnit = 1f;

        /// <summary>A pointer move to <paramref name="position"/> (0..1) during a press (and the press's own position).</summary>
        internal Action<float> Dragged;
        /// <summary>The press ended (released, lost capture or the lost-release tick).</summary>
        internal Action Released;
        /// <summary>The current value as the value field shows it when it opens.</summary>
        internal Func<string> ReadEntryText;
        /// <summary>Applies the typed text; the row parses, clamps and snaps it, then refreshes.</summary>
        internal Action<string> CommitEntryText;
        /// <summary>The value field closed without applying (Esc): the row refreshes its label.</summary>
        internal Action CancelledEntry;

        /// <summary>The slider position shown (0..1).</summary>
        internal float Position => _position;
        /// <summary>A press is held (a pointer drag, or <see cref="PressForTest"/>).</summary>
        internal bool Pressed => _pressed;
        /// <summary>The inline value field is open and owns the keys.</summary>
        internal bool Editing => _editing;
        /// <summary>The bench's and tests' held press: <see cref="Tick"/> does not end it.</summary>
        internal bool HoldForTest { get; set; }
        internal TextField EntryForTest => _entry;
        internal VisualElement TrackForTest => _track;
        internal VisualElement KnobForTest => _knob;
        internal VisualElement FillForTest => _fill;
        internal VisualElement KnobDotForTest => _knobDot;

        internal PcMenuSlider()
        {
            AddToClassList("pc-slider");
            pickingMode = PickingMode.Position;
            _track = new VisualElement { pickingMode = PickingMode.Ignore };
            _track.AddToClassList("pc-slider-track");
            _fill = new VisualElement { pickingMode = PickingMode.Ignore };
            _fill.AddToClassList("pc-slider-fill");
            _track.Add(_fill);
            Add(_track);
            _knob = new VisualElement { pickingMode = PickingMode.Ignore };
            _knob.AddToClassList("pc-slider-knob");
            _knobDot = new VisualElement { pickingMode = PickingMode.Ignore };
            _knobDot.AddToClassList("pc-slider-knob-dot");
            _knob.Add(_knobDot);
            Add(_knob);
            RegisterCallback<GeometryChangedEvent>(_ => Layout());
            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
            RegisterCallback<PointerCaptureOutEvent>(_ => Release());
        }

        /// <summary>The value shown (0..1), without notifying the row.</summary>
        internal void SetPosition(float position)
        {
            _position = float.IsNaN(position) ? 0f : Mathf.Clamp01(position);
            Layout();
        }

        /// <summary>Places the handle and the fill from the laid-out width: the handle's centre travels from half a
        /// handle in from the left edge to half a handle in from the right edge, and the fill (drawn inside the
        /// track's border) ends exactly at that centre. Nothing to do until the slider has a width.</summary>
        private void Layout()
        {
            float w = layout.width;
            if (float.IsNaN(w) || w <= 0f) return;
            _travelPx = Mathf.Max(0f, w - KnobSize);
            _knob.style.left = _position * _travelPx;
            _fill.style.width = Mathf.Max(0f, _position * _travelPx - TrackBorder);
        }

        // ---- the pointer ----

        private void OnPointerDown(PointerDownEvent e)
        {
            if (e.button != 0 || !enabledInHierarchy) return;
            if (e.ctrlKey || e.commandKey)
            {
                e.StopImmediatePropagation();
                OpenEntry();
                return;
            }
            if (_pointer >= 0 || _pressed || _editing) return;
            CancelOtherEntry();
            if (!TakeTrack()) return;
            _pointer = e.pointerId;
            _pressed = true;
            AddToClassList("pc-slider-dragging");
            this.CapturePointer(e.pointerId);
            e.StopImmediatePropagation();
            DragToScreenX(e.position.x * _pixelsPerUnit);
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            if (e.pointerId != _pointer || !_pressed) return;
            e.StopImmediatePropagation();
            var pointer = UnityEngine.InputSystem.Pointer.current;
            float deviceX = pointer?.position.ReadValue().x ?? 0f;
            float x = ScreenX(e.position.x, ScreenPixelsPerUnit(this), pointer != null, deviceX);
            DragToScreenX(x);
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (e.pointerId != _pointer) return;
            e.StopImmediatePropagation();
            Release();
        }

        /// <summary>The track's place on the screen as it is laid out now: the span the knob's centre travels, the
        /// slider's width less the knob's (in screen pixels). False when it is not laid out.</summary>
        private bool TakeTrack()
        {
            Rect r = worldBound;
            float knob = _knob.worldBound.width;
            if (!(knob >= 0f) || knob >= r.width) knob = KnobSize;
            if (!(r.width - knob > 1f)) return false;
            _pixelsPerUnit = ScreenPixelsPerUnit(this);
            _trackLeft = (r.xMin + knob / 2f) * _pixelsPerUnit;
            _trackWidth = (r.width - knob) * _pixelsPerUnit;
            return true;
        }

        private void DragToScreenX(float x)
        {
            float pos = PositionAt(x, _trackLeft, _trackWidth);
            SetPosition(pos);
            Dragged?.Invoke(pos);
        }

        /// <summary>Where on the track (0..1) a pointer at screen x <paramref name="x"/> is, for a track that starts at
        /// <paramref name="left"/> and is <paramref name="width"/> screen pixels wide.</summary>
        internal static float PositionAt(float x, float left, float width) =>
            width > 0f ? Mathf.Clamp01((x - left) / width) : 0f;

        /// <summary>The pointer's screen x for a move: the device's own (the Input System's, screen pixels) when there
        /// is a pointer device, else the event's panel x in screen pixels. A new UI size changes the event's units under
        /// the pointer, so the device's steady screen x is read.</summary>
        internal static float ScreenX(float eventX, float pixelsPerUnit, bool hasDevice, float deviceX) =>
            hasDevice ? deviceX : eventX * pixelsPerUnit;

        /// <summary>Screen pixels per panel unit for the panel <paramref name="element"/> is in (1 outside a panel).</summary>
        private static float ScreenPixelsPerUnit(VisualElement element)
        {
            var root = element.panel?.visualTree;
            float w = root != null ? root.layout.width : 0f;
            return w > 1f && !float.IsNaN(w) ? Screen.width / w : 1f;
        }

        /// <summary>The press, as the pointer's does at screen x <paramref name="screenX"/>: Ctrl (or Cmd) opens the
        /// value field, else the track is taken and the value follows the pointer.</summary>
        internal bool Down(float screenX, bool ctrl)
        {
            if (ctrl) { OpenEntry(); return true; }
            if (_pointer >= 0 || _pressed || _editing) return false;
            CancelOtherEntry();
            if (!TakeTrack()) return false;
            _pressed = true;
            AddToClassList("pc-slider-dragging");
            DragToScreenX(screenX);
            return true;
        }

        /// <summary>EditMode tests and the bench: a press held on the slider (as a pointer down does), so
        /// <see cref="MoveTo"/> is a drag's move.</summary>
        internal void PressForTest() { _pressed = true; AddToClassList("pc-slider-dragging"); }

        /// <summary>EditMode tests: the pointer moved to <paramref name="position"/> (0..1) during a press.</summary>
        internal void MoveTo(float position)
        {
            SetPosition(position);
            Dragged?.Invoke(position);
        }

        /// <summary>EditMode tests: a complete click at <paramref name="position"/> (0..1): press, move there, release.</summary>
        internal void ClickAt(float position)
        {
            _pressed = true;
            MoveTo(position);
            Release();
        }

        /// <summary>The pointer let go (or capture was lost): the row takes the value the drag ended on.</summary>
        internal void Release()
        {
            if (!_pressed) return;
            if (_pointer >= 0)
            {
                if (panel != null && this.HasPointerCapture(_pointer)) this.ReleasePointer(_pointer);
                _pointer = -1;
            }
            _pressed = false;
            HoldForTest = false;
            RemoveFromClassList("pc-slider-dragging");
            Released?.Invoke();
        }

        /// <summary>Per open frame (the Interface scale row's): a release the slider never saw (the pointer left the
        /// window) still ends the drag; a held bench press (<see cref="HoldForTest"/>) stays held.</summary>
        internal void Tick(bool buttonHeld)
        {
            if (_pressed && !buttonHeld && !HoldForTest) Release();
        }

        // ---- the value field ----

        /// <summary>Makes <paramref name="label"/> the row's value: a click on it opens the value field, which takes its
        /// place while open (the label is hidden and the field shown in the same slot).</summary>
        internal void BindValueLabel(Label label)
        {
            _valueLabel = label;
            if (label == null) return;
            label.pickingMode = PickingMode.Position;
            label.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || !enabledInHierarchy) return;
                e.StopPropagation();
                OpenEntry();
            });
            _entry = new TextField { isDelayed = false, maxLength = 12, name = "pc-slider-entry" };
            _entry.AddToClassList("pc-slider-entry");
            _entry.style.display = DisplayStyle.None;
            FfxuKeys.FocusOnDemand(_entry);
            _entry.RegisterCallback<KeyDownEvent>(OnEntryKeyDown);
            if (label.parent != null)
            {
                int index = label.parent.IndexOf(label);
                label.parent.Insert(index + 1, _entry);
            }
        }

        /// <summary>Opens the small value field in place (Ctrl+click, or a click on the value label).</summary>
        internal void OpenEntry()
        {
            if (_editing || _entry == null || !enabledInHierarchy) return;
            if (_pressed) Release();
            CancelOtherEntry();
            _editing = true;
            _openEntry = this;
            string text = ReadEntryText?.Invoke() ?? "";
            _entry.SetValueWithoutNotify(text);
            _entry.style.display = DisplayStyle.Flex;
            if (_valueLabel != null) _valueLabel.style.display = DisplayStyle.None;
            AddToClassList("pc-slider-editing");
            FfxuKeys.FocusField(_entry);
            _entry.SelectRange(0, text.Length);
            // A focus set while the opening pointer-down is still dispatching does not stick in a player
            // (local-box live, focusedElement null right after): take the keys again once the dispatch is over.
            schedule.Execute(FocusEntryAgain);
        }

        /// <summary>Another slider's open value field closes without applying (its row shows its value again).</summary>
        private void CancelOtherEntry()
        {
            var other = _openEntry;
            if (other != null && other != this) other.CancelEntry();
        }

        private void FocusEntryAgain()
        {
            if (!_editing || _entry == null) return;
            FfxuKeys.FocusField(_entry);
            _entry.SelectRange(0, _entry.text.Length);
        }

        /// <summary>Enter: hands the typed text to the row (which parses, clamps, snaps and refreshes).</summary>
        internal void CommitEntry()
        {
            if (!_editing) return;
            string text = _entry != null ? _entry.value : "";
            CloseEntry();
            CommitEntryText?.Invoke(text);
        }

        /// <summary>Esc: closes the value field and leaves the value as it was.</summary>
        internal void CancelEntry()
        {
            if (!_editing) return;
            CloseEntry();
            CancelledEntry?.Invoke();
        }

        private void CloseEntry()
        {
            if (!_editing) return;
            _editing = false;
            if (_openEntry == this) _openEntry = null;
            if (_entry != null)
            {
                FfxuKeys.SetInputFocusable(_entry, false);
                _entry.Blur();
                _entry.style.display = DisplayStyle.None;
            }
            if (_valueLabel != null) _valueLabel.style.display = DisplayStyle.Flex;
            RemoveFromClassList("pc-slider-editing");
        }

        private void OnEntryKeyDown(KeyDownEvent e)
        {
            if (!_editing) return;
            if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
            {
                e.StopPropagation();
                CommitEntry();
            }
            else if (e.keyCode == KeyCode.Escape)
            {
                e.StopPropagation();
                CancelEntry();
            }
        }

        /// <summary>EditMode tests: the field's text, as typing it would leave it.</summary>
        internal string EntryTextForTest => _entry != null ? _entry.value : "";

        internal void SetEntryTextForTest(string text)
        {
            if (_entry != null) _entry.SetValueWithoutNotify(text);
        }
    }
}
