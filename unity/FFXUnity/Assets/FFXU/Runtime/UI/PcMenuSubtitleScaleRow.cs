// FFXU (lane B282, subtitle-scale, lane B505 slider-control): Settings › Interface "Subtitle size" slider row (50%-200%
// on top of Interface scale) on the shared PcMenuSlider.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One line: the name, a semi-logarithmic slider over <see cref="SubtitleScale.ToPosition"/> (50%-200%, 100% at
    /// the exact middle), a Reset button (returns to the default, <see cref="SubtitleScale.Default"/>), and the value
    /// label. Left/Right, the pad, the mouse wheel and dragging step <see cref="SubtitleScale.Stops"/> and apply live at
    /// once; Confirm (Enter/pad A) resets to the default too. A click anywhere on the track sets the value there and
    /// starts a drag; Ctrl+click (or a click on the value) opens the value field, and Enter applies the typed percent
    /// (snapped to a stop) live at once. When <c>--subtitle-scale</c> pins the run, the row is greyed and read-only and
    /// shows <c>(command line)</c>.
    /// </summary>
    internal sealed class PcMenuSubtitleScaleRow
    {
        internal readonly VisualElement Root;
        private readonly PcMenuSlider _slider;
        private readonly Button _reset;
        private readonly Label _value;
        private readonly Func<float> _read;
        private readonly Func<float> _readUiScale;
        private readonly Action<float> _write;
        private readonly bool _pinned;
        private float _lastUiScale = -1f;
        private int _lastWidth = -1, _lastHeight = -1;
        internal string Name { get; }
        internal bool Pinned => _pinned;
        internal string ValueText => _value.text;
        internal float Position => _slider.Position;
        /// <summary>Tests (lane B322): whether the Reset button can be pressed (it has nothing to do at the default).</summary>
        internal bool ResetEnabledForTest => _reset.enabledSelf;
        /// <summary>The row's shared slider (tests and the live self-test).</summary>
        internal PcMenuSlider Slider => _slider;

        internal PcMenuSubtitleScaleRow(
            VisualElement parent, string name, Func<float> read, Func<float> readUiScale, Action<float> write, bool pinned)
        {
            Name = name;
            _read = read;
            _readUiScale = readUiScale;
            _write = write;
            _pinned = pinned;
            Root = new VisualElement { name = "scale-" + name.ToLowerInvariant().Replace(' ', '-') };
            Root.AddToClassList("pc-setting");
            Root.AddToClassList("pc-audio-row");
            var label = new Label(name) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList("pc-audio-name");
            Root.Add(label);
            _slider = new PcMenuSlider();
            _slider.AddToClassList("pc-audio-slider");
            _slider.Dragged = Dragged;
            _slider.ReadEntryText = () => SubtitleScale.Percent(SubtitleScale.Clamp(_read()));
            _slider.CommitEntryText = CommitEntryText;
            _slider.CancelledEntry = Refresh;
            Root.Add(_slider);
            _reset = new Button(Reset) { text = "Reset", tooltip = "Reset to " + SubtitleScale.Percent(SubtitleScale.Default) };
            _reset.AddToClassList("pc-scale-reset");
            Root.Add(_reset);
            _value = new Label { enableRichText = false };
            _value.AddToClassList("pc-audio-value");
            Root.Add(_value);
            _slider.BindValueLabel(_value);
            Root.RegisterCallback<WheelEvent>(e =>
            {
                int d = PcMenuAudioRow.WheelStep(e.delta.y);
                if (d == 0) return;
                Step(d);
                e.StopPropagation();
            });
            if (_pinned)
            {
                Root.AddToClassList("pc-binding-fixed");
                Root.AddToClassList("ui-row-disabled");
                _slider.SetEnabled(false);
                _reset.SetEnabled(false);
            }
            FfxuKeys.DisableFocusRecursive(Root);
            parent.Add(Root);
            Refresh();
        }

        /// <summary>Left/Right on keyboard/pad or mouse wheel: next stop, applied live. Confirm (0) resets to the default.</summary>
        internal void Step(int direction)
        {
            if (_pinned) return;
            if (direction == 0) { Reset(); return; }
            float next = SubtitleScale.Step(_read(), direction);
            _write(next);
            Refresh();
        }

        /// <summary>Slider move to <paramref name="position"/> (0..1): snaps to a stop and applies live at once.</summary>
        internal void Dragged(float position)
        {
            if (_pinned) { Refresh(); return; }
            float setting = SubtitleScale.SnapPosition(position);
            if (Mathf.Abs(setting - _read()) > 1e-4f) _write(setting);
            Refresh();
        }

        /// <summary>Enter in the value field: the typed percent (or factor, <see cref="SubtitleScale.Parse"/>) snapped
        /// to a stop and applied live at once. Text the row cannot parse leaves the value as it was.</summary>
        private void CommitEntryText(string text)
        {
            if (_pinned) { Refresh(); return; }
            float? setting = SubtitleScale.Parse(text);
            if (setting != null && Mathf.Abs(setting.Value - _read()) > 1e-4f) _write(SubtitleScale.Snap(setting.Value));
            Refresh();
        }

        /// <summary>Resets Subtitle size to the default 140% (no-op when pinned by the command line or already there:
        /// 100% is a size the player can pick and keep, lane B322).</summary>
        internal void Reset()
        {
            if (_pinned) return;
            if (Mathf.Abs(_read() - SubtitleScale.Default) > 1e-4f) _write(SubtitleScale.Default);
            Refresh();
        }

        /// <summary>Per open frame: keeps the fit hint current if Interface scale or the window size changed.</summary>
        internal void Tick()
        {
            float ui = _readUiScale();
            int w = Screen.width, h = Screen.height;
            if (Mathf.Abs(ui - _lastUiScale) > 1e-4f || w != _lastWidth || h != _lastHeight) Refresh();
        }

        internal void Refresh()
        {
            float setting = SubtitleScale.Clamp(_read());
            float ui = _readUiScale();
            int w = Screen.width, h = Screen.height;
            _lastUiScale = ui;
            _lastWidth = w;
            _lastHeight = h;
            _slider.SetPosition(SubtitleScale.ToPosition(setting));
            _reset.SetEnabled(!_pinned && !SubtitleScale.IsDefault(setting));
            Ui.Text(_value, Label(setting, ui, w, h, _pinned));
        }

        /// <summary>"100%", "200% (fits at 154%)", or "150%  (command line)".</summary>
        internal static string Label(float setting, float uiScale, int width, int height, bool pinned = false)
        {
            string baseText = SubtitleScale.Capped(uiScale, setting, width, height)
                ? SubtitleScale.Percent(setting) + " (fits at " + SubtitleScale.LargestShownPercent(uiScale, width, height) + "%)"
                : SubtitleScale.Percent(setting);
            return pinned ? baseText + "  (command line)" : baseText;
        }

        internal void Select(bool selected) => Root.EnableInClassList("ui-row-selected", selected);
    }
}
