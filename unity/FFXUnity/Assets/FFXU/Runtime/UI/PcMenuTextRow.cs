// FFXU (lane mp-stage1-polish): a Settings row whose value is typed (the multiplayer relay's address).
#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One line: the name and the value. Confirm or a click opens a text field in the value's place; Enter (or the pad's
    /// South) applies what is typed, Esc (or East) leaves the value as it was. Text the setting refuses keeps the field open,
    /// with the reason in <see cref="Refused"/>. The menu reads the keys (<see cref="PauseView"/>, by way of
    /// <see cref="OptionsPanel.EntryEditing"/>), not the field: the Enter that opens the field reaches it too.
    /// </summary>
    internal sealed class PcMenuTextRow
    {
        /// <summary>For this many frames the field takes the focus back when the key or click that opened it moves it away.</summary>
        private const int FocusFrames = 3;

        internal readonly VisualElement Root;
        private readonly Label _value;
        private readonly TextField _entry;
        private readonly Func<string> _show, _edit;
        private readonly Func<string, string?> _write;
        private readonly bool _pinned;
        private int _focusFrom = -1;
        private bool _focusGiven, _selectAll;

        /// <summary>The field is open and owns the keys.</summary>
        internal bool Editing { get; private set; }
        /// <summary>Why the text typed last was not taken, or null.</summary>
        internal string? Refused { get; private set; }
        internal string ValueText => _value.text;

        /// <param name="show">The value as the closed row shows it.</param>
        /// <param name="edit">The value as the field opens with it.</param>
        /// <param name="write">Applies the typed text; null, or why it is refused.</param>
        /// <param name="pinned">The command line holds the value for this run: the row only shows it.</param>
        /// <param name="clicked">A click on the row, before the field opens.</param>
        internal PcMenuTextRow(VisualElement parent, string name, int maxLength, Func<string> show, Func<string> edit,
            Func<string, string?> write, bool pinned, Action clicked)
        {
            _show = show; _edit = edit; _write = write; _pinned = pinned;
            Root = new VisualElement { name = "text-" + name.ToLowerInvariant().Replace(' ', '-') };
            Root.AddToClassList("pc-setting");
            Root.AddToClassList("pc-audio-row");
            var label = new Label(name) { enableRichText = false, pickingMode = PickingMode.Ignore };
            label.AddToClassList("pc-audio-name");
            Root.Add(label);
            _value = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
            _value.AddToClassList("pc-text-value");
            Root.Add(_value);
            _entry = new TextField { isDelayed = false, maxLength = maxLength, name = "pc-text-entry" };
            _entry.AddToClassList("pc-text-entry");
            _entry.style.display = DisplayStyle.None;
            _entry.textSelection.selectAllOnFocus = false;
            FfxuKeys.FocusOnDemand(_entry);
            Root.Add(_entry);
            if (pinned) Root.AddToClassList("pc-binding-fixed");
            Root.RegisterCallback<ClickEvent>(e =>
            {
                if (Editing) return;
                clicked();
                Open();
                e.StopPropagation();
            });
            parent.Add(Root);
            Refresh();
        }

        internal void Open()
        {
            if (Editing || _pinned) return;
            Editing = true;
            Refused = null;
            string text = _edit();
            _entry.SetValueWithoutNotify(text);
            Swap();
            TakeFocus(true);
        }

        /// <summary>Applies the typed text. The field closes when it is taken and stays open when it is not.</summary>
        internal void Commit()
        {
            if (!Editing) return;
            Refused = _write(_entry.value ?? "");
            if (Refused == null) Close();
            else TakeFocus(false); // Enter took the focus from the text; the caret stays where the mistake is mended
        }

        internal void Cancel()
        {
            if (!Editing) return;
            Refused = null;
            Close();
        }

        private void Close()
        {
            Editing = false;
            _focusFrom = -1;
            FfxuKeys.SetInputFocusable(_entry, false);
            Swap();
            Refresh();
        }

        private void Swap()
        {
            _entry.style.display = Editing ? DisplayStyle.Flex : DisplayStyle.None;
            _value.style.display = Editing ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void TakeFocus(bool selectAll)
        {
            _focusFrom = Time.frameCount;
            _focusGiven = false;
            _selectAll = selectAll;
            FfxuKeys.SetInputFocusable(_entry, true);
        }

        /// <summary>Per open frame: the field takes the keys the frame after it opened, once the key that opened it is over.</summary>
        internal void Tick()
        {
            if (_focusFrom < 0) return;
            int age = Time.frameCount - _focusFrom;
            if (age < 1) return;
            if (!_focusGiven || !Focused)
            {
                _focusGiven = true;
                FfxuKeys.FocusField(_entry);
                if (_selectAll) _entry.SelectAll();
            }
            if (age >= FocusFrames) _focusFrom = -1;
        }

        /// <summary>What is typed goes into the field.</summary>
        internal bool Focused => _entry.panel?.focusController?.focusedElement is VisualElement f && (f == _entry || _entry.Contains(f));

        internal void Refresh() => Ui.Text(_value, _show());
        internal void Select(bool selected) => Root.EnableInClassList("ui-row-selected", selected);
        internal void SetTextForTest(string text) => _entry.SetValueWithoutNotify(text);
    }
}
