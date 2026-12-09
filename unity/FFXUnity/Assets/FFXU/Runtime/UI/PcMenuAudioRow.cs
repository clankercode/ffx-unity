using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One audio channel on one line: its name, a speaker button that mutes, a 0-100 % slider and the value ("50%" or
    /// "Muted"). The volume-mixer pattern: dragging to 0 shows muted; muting keeps the last level, greyed, and
    /// unmuting restores it; dragging while muted unmutes. The speaker is drawn in USS (no glyph), and the value
    /// strings come from a table made once, so changing a level allocates nothing.
    /// </summary>
    internal sealed class PcMenuAudioRow
    {
        private static readonly string[] Percent = MakePercent();
        internal const string MutedText = "Muted";
        internal readonly VisualElement Root;
        private readonly Button _speaker;
        private readonly VisualElement _cone;
        private readonly Slider _slider;
        private readonly Label _value;
        private readonly Func<float> _read;
        private readonly Func<bool> _readMuted;
        private readonly Action<float, bool> _write;
        private bool _enabled = true;
        internal string Name { get; }
        internal bool Enabled => _enabled;
        internal float Level => _read();
        internal bool Muted => _readMuted() || _read() <= 0;
        internal string ValueText => _value.text;

        /// <param name="write">Receives the level (0..1) and the mute state whenever either changes.</param>
        internal PcMenuAudioRow(VisualElement parent, string name, Func<float> read, Func<bool> muted, Action<float, bool> write)
        {
            Name = name; _read = read; _readMuted = muted; _write = write;
            Root = new VisualElement { name = "audio-" + name.ToLowerInvariant().Replace(' ', '-') };
            Root.AddToClassList("pc-setting");
            Root.AddToClassList("pc-audio-row");
            var label = new Label(name) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList("pc-audio-name");
            Root.Add(label);
            _speaker = new Button(ToggleMute) { tooltip = "Mute" };
            _speaker.AddToClassList("pc-audio-speaker");
            var body = new VisualElement { pickingMode = PickingMode.Ignore };
            body.AddToClassList("pc-speaker-body");
            _cone = new VisualElement { pickingMode = PickingMode.Ignore };
            _cone.AddToClassList("pc-speaker-cone");
            var slash = new VisualElement { pickingMode = PickingMode.Ignore };
            slash.AddToClassList("pc-speaker-slash");
            _speaker.Add(body); _speaker.Add(_cone); _speaker.Add(slash);
            Root.Add(_speaker);
            _slider = new Slider(0, 1) { pageSize = 0.05f };
            _slider.AddToClassList("pc-audio-slider");
            _slider.RegisterValueChangedCallback(e => Set(e.newValue, false));
            Root.Add(_slider);
            _value = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
            _value.AddToClassList("pc-audio-value");
            Root.Add(_value);
            // Lane B182 (owner 2026-12-09): the wheel anywhere over the row (the slider, its name or its value) steps
            // it like Left/Right, up = louder; the Settings page under it doesn't scroll.
            Root.RegisterCallback<WheelEvent>(OnWheel);
            FfxuKeys.DisableFocusRecursive(Root);
            parent.Add(Root);
            Refresh();
        }

        /// <summary>Disabled until its channel exists (keyboard and pad skip it); the reason shows as the value.</summary>
        internal void SetAvailable(bool available, string reason)
        {
            _enabled = available;
            Root.SetEnabled(available);
            Root.EnableInClassList("ui-row-disabled", !available);
            if (!available) Ui.Text(_value, reason); else Refresh();
        }

        /// <summary>Left/Right on the keyboard or pad: a 5 % step. A step up from muted unmutes.</summary>
        internal void Step(int direction)
        {
            if (!_enabled) return;
            float next = Mathf.Clamp01(Mathf.Round((_read() + direction * 0.05f) * 20) / 20);
            if (_readMuted() && direction > 0) next = Mathf.Max(next, 0.05f);
            Set(next, false);
        }

        /// <summary>The mouse wheel over the row: one 5 % step per notch, up = louder (the same step as Left/Right).
        /// The event stops here so the page under it doesn't scroll too.</summary>
        private void OnWheel(WheelEvent e)
        {
            if (Wheel(e.delta.y)) e.StopPropagation();
        }

        /// <summary>One wheel notch of <paramref name="deltaY"/>: a step, or nothing for a sideways scroll. True when it
        /// was taken (a disabled row still takes it, so the page doesn't scroll from under the pointer).</summary>
        internal bool Wheel(float deltaY)
        {
            int direction = WheelStep(deltaY);
            if (direction == 0) return false;
            Step(direction);
            return true;
        }

        /// <summary>Wheel delta to a step: up (negative y in UI Toolkit) is +1, down is -1, none is 0.</summary>
        internal static int WheelStep(float deltaY) => deltaY < 0 ? 1 : deltaY > 0 ? -1 : 0;

        /// <summary>Confirm or the speaker: mute keeps the level; unmute restores it (or 50 % if it was 0).</summary>
        internal void ToggleMute()
        {
            if (!_enabled) return;
            if (Muted) _write(_read() <= 0 ? 0.5f : _read(), false);
            else _write(_read(), true);
            Refresh();
        }

        private void Set(float level, bool muted)
        {
            if (!_enabled) { Refresh(); return; }
            level = Mathf.Clamp01(level);
            // Any drag or step changes the level and unmutes; 0 reads as muted without losing the old level's mute.
            _write(level, muted);
            Refresh();
        }

        internal void Refresh()
        {
            float level = _read();
            bool muted = Muted;
            _slider.SetValueWithoutNotify(level);
            _slider.EnableInClassList("pc-audio-muted", muted);
            _speaker.EnableInClassList("pc-audio-speaker-muted", muted);
            if (_enabled) Ui.Text(_value, muted ? MutedText : Percent[Mathf.Clamp(Mathf.RoundToInt(level * 100), 0, 100)]);
        }

        internal void Select(bool selected) => Root.EnableInClassList("ui-row-selected", selected);

        private static string[] MakePercent()
        {
            var values = new string[101];
            for (int i = 0; i < values.Length; i++) values[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
            return values;
        }
    }
}
