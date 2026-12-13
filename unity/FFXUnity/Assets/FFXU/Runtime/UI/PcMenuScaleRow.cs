// FFXU (lane B273, ui-scale): Settings › Interface "Interface scale" as a semi-logarithmic slider (30%-400%).
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One line: the name, a slider over <see cref="InterfaceScale.ToPosition"/> (log scale, 100% near the middle) and
    /// the value. Left/Right, the pad and the wheel step one <see cref="InterfaceScale.Stops"/> stop and apply at once; a
    /// mouse drag snaps to the stops and shows the value as it moves, and the UI takes the new size when the button is
    /// let go (resizing the panel under a held pointer would move the slider under it and feed back into the drag).
    /// </summary>
    internal sealed class PcMenuScaleRow
    {
        internal readonly VisualElement Root;
        private readonly Slider _slider;
        private readonly Label _value;
        private readonly Func<float> _read;
        private readonly Action<float, bool> _write;
        private float _pending = -1;
        private float _fit = -1;
        private bool _pressed;
        internal string Name { get; }
        internal string ValueText => _value.text;
        internal float Position => _slider.value;
        internal bool Dragging => _pending > 0;

        /// <param name="write">Receives the snapped setting and whether to apply it to the UI now (false while dragging).</param>
        internal PcMenuScaleRow(VisualElement parent, string name, Func<float> read, Action<float, bool> write)
        {
            Name = name; _read = read; _write = write;
            Root = new VisualElement { name = "scale-" + name.ToLowerInvariant().Replace(' ', '-') };
            Root.AddToClassList("pc-setting");
            Root.AddToClassList("pc-audio-row");
            var label = new Label(name) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList("pc-audio-name");
            Root.Add(label);
            _slider = new Slider(0, 1) { pageSize = 0 };
            _slider.AddToClassList("pc-audio-slider");
            _slider.RegisterValueChangedCallback(e => Dragged(e.newValue));
            _slider.RegisterCallback<PointerDownEvent>(_ => _pressed = true, TrickleDown.TrickleDown);
            _slider.RegisterCallback<PointerUpEvent>(_ => Release(), TrickleDown.TrickleDown);
            _slider.RegisterCallback<PointerCaptureOutEvent>(_ => Release(), TrickleDown.TrickleDown);
            Root.Add(_slider);
            _value = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
            _value.AddToClassList("pc-audio-value");
            Root.Add(_value);
            Root.RegisterCallback<WheelEvent>(e => { int d = PcMenuAudioRow.WheelStep(e.delta.y); if (d != 0) { Step(d); e.StopPropagation(); } });
            FfxuKeys.DisableFocusRecursive(Root);
            parent.Add(Root);
            Refresh();
        }

        /// <summary>Left/Right on the keyboard or pad (and the wheel): the next stop, applied at once.</summary>
        internal void Step(int direction)
        {
            if (direction == 0) return;
            _pending = -1;
            _write(InterfaceScale.Step(_read(), direction), true);
            Refresh();
        }

        /// <summary>A slider move to <paramref name="position"/> (0..1), as a drag does: snapped, shown, applied on release.</summary>
        internal void Dragged(float position)
        {
            float setting = InterfaceScale.SnapPosition(position);
            _pending = setting;
            _write(setting, false);
            Ui.Text(_value, Label(setting));
            if (!_pressed) Release(); // a value set without a held pointer (a click on the track, a test): apply now
        }

        /// <summary>The pointer let go (or was lost): the UI takes the dragged size.</summary>
        internal void Release()
        {
            _pressed = false;
            if (_pending <= 0) return;
            float setting = _pending;
            _pending = -1;
            _write(setting, true);
            Refresh();
        }

        /// <summary>Per open frame: a release the slider never saw (the pointer left the window) still applies.</summary>
        internal void Tick(bool buttonHeld)
        {
            if (_pending > 0 && !buttonHeld) Release();
            // review of lane B273: a resize changes what fits; the label says so without reopening the menu
            float fit = InterfaceScale.FitPanel();
            if (Mathf.Abs(fit - _fit) > 1e-4f) { _fit = fit; Refresh(); }
        }

        internal void Refresh()
        {
            float setting = _read();
            if (_pending <= 0) _slider.SetValueWithoutNotify(InterfaceScale.ToPosition(setting));
            Ui.Text(_value, Label(_pending > 0 ? _pending : setting));
        }

        /// <summary>"80%", or "400% (fits at 162%)" when the window can't hold the panel that large (review of lane B273:
        /// the limit depends on the window's shape, <see cref="InterfaceScale.FitPanel(int, int)"/>).</summary>
        internal static string Label(float setting, int width, int height) =>
            InterfaceScale.Capped(setting, width, height)
                ? InterfaceScale.Percent(setting) + " (fits at " + InterfaceScale.LargestShownPercent(width, height) + "%)"
                : InterfaceScale.Percent(setting);

        internal static string Label(float setting) => Label(setting, Screen.width, Screen.height);

        internal void Select(bool selected) => Root.EnableInClassList("ui-row-selected", selected);
    }
}
