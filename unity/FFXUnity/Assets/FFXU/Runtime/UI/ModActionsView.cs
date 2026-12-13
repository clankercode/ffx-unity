// FFXU (lane B290, mod-actions): the Esc menu's Mods page: the mods that added actions, each one's actions, and a
// filter over all of them. Drawn in the menu's page area (Esc › Mods, Settings › Mods › Mod actions).
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The Mods page (<see cref="ModActions"/>): first the mods that have actions, by name, each with its count; a mod
    /// opens its list of actions; Confirm runs one. With many actions a filter box over the list finds an action by any
    /// word of its mod's name, its label or its description (keyboard: Tab or a click; Esc or Enter leaves it). Every
    /// list scrolls, and takes the mouse (hover, click, wheel), the keys and the pad. Built once; nothing runs while the
    /// page is not shown.
    /// </summary>
    internal sealed class ModActionsView
    {
        /// <summary>With more actions than this (all mods together), the filter box shows.</summary>
        internal const int FilterAt = 12;
        internal enum Level { Mods, Actions, Filter }

        private readonly VisualElement _root;
        private readonly TextField _filter;
        private readonly ScrollView _scroll;
        private readonly MenuList _list;
        private readonly Label _empty, _description, _note;
        private readonly Action<int, bool> _select;
        private readonly List<string> _rows = new List<string>(), _counts = new List<string>();
        private readonly List<(ModActionGroup Group, ModAction Action)> _found = new List<(ModActionGroup, ModAction)>();
        private readonly List<string> _countTexts = new List<string>();
        private ModActionGroup _group;
        private Level _level;
        private int _cursor, _version = -1, _noteVersion = -1, _modCursor;
        private bool _shown, _filterOn;
        private string _filterText = "";

        internal VisualElement Root => _root;
        internal Level Current => _level;
        internal int Cursor => _cursor;
        internal int RowCount => _rows.Count;
        internal string RowText(int i) => (uint)i < (uint)_rows.Count ? _rows[i] : "";
        internal string Title => _level == Level.Actions && _group != null ? _group.Name : "Mods";
        internal bool FilterShown => _filterOn;
        internal string Description => _description.text;
        internal string NoteText => _note.text;
        /// <summary>The filter box can take the keys (only between Tab or a click and leaving it).</summary>
        internal bool FilterFocusable => _filter.focusable;
        /// <summary>The live check's view of the box's keys: what has the focus, and whether the box can take it.</summary>
        internal string FocusReport()
        {
            var f = _filter.panel?.focusController?.focusedElement as VisualElement;
            return $"focused {(f == null ? "nothing" : f.GetType().Name + " '" + f.name + "'")}, box focusable {_filter.focusable}, "
                + $"shown {_filterOn}, on a panel {_filter.panel != null}, on screen {FfxuKeys.IsElementVisibleOnScreen(_filter)}";
        }
        internal bool FilterFocused => _filterOn && _filter.panel?.focusController?.focusedElement is VisualElement f && (f == _filter || _filter.Contains(f));
        /// <summary>The box has the keys or is about to (Tab was pressed; it takes them next frame).</summary>
        internal bool FilterHasKeys => _filterOn && (_focusFrom >= 0 || FilterFocused);

        internal ModActionsView(VisualElement parent, Ui ui)
        {
            _root = new VisualElement { name = "pc-mod-actions", pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
            _root.AddToClassList("pc-page-fill");
            _root.AddToClassList("pc-mods-page");
            parent.Add(_root);
            _filter = new TextField { name = "pc-mods-filter", isDelayed = false, maxLength = 48 };
            _filter.AddToClassList("pc-mods-filter");
            _filter.textEdition.placeholder = "Filter: type a mod, action or word";
            _filter.textEdition.hidePlaceholderOnFocus = false;
            _filter.RegisterValueChangedCallback(e => SetFilter(e.newValue));
            // the box takes the keys only when asked (Tab or a click): focusable while merely shown, UI Toolkit's own
            // navigation moved the focus into it and every arrow then sent the cursor back to the top (live, 2026-12-14)
            FfxuKeys.FocusOnDemand(_filter);
            _root.Add(_filter);
            _scroll = new ScrollView();
            _scroll.AddToClassList("pc-settings-scroll");
            _scroll.AddToClassList("pc-mods-scroll");
            FfxuKeys.DisableFocusRecursive(_scroll);
            _root.Add(_scroll);
            _select = Select;
            _list = ui.Menu(_scroll.contentContainer, "pc-mod-actions-rows");
            _empty = Ui.Label(_scroll.contentContainer, "ui-copy", "");
            _description = Ui.Label(_root, "ui-copy", "");
            _description.AddToClassList("pc-mods-description");
            _note = Ui.Label(_root, "ui-copy", "");
            _note.AddToClassList("pc-mods-note");
            Ui.Show(_filter, false);
            OptionsPanel.Move(_root, false);
        }

        /// <summary>Opens on the mods list (a mod's actions when only one mod has any).</summary>
        internal void Open()
        {
            _shown = true;
            _filterText = "";
            _filter.SetValueWithoutNotify("");
            _modCursor = 0;
            Rebuild(true);
            if (ModActions.Groups.Count == 1) OpenGroup(ModActions.Groups[0]);
            OptionsPanel.Move(_root, true);
        }

        internal void Hide()
        {
            if (!_shown) return;
            _shown = false;
            BlurFilter();
            OptionsPanel.Move(_root, false);
        }

        /// <summary>The page's frame while shown: rebuilds only when the mods' actions or the last outcome changed.</summary>
        internal void Tick()
        {
            if (!_shown) return;
            // the box takes the keys a frame after Tab or the pad's North: that same Tab reaches UI Toolkit as a key
            // press at the panel (nothing had the focus when it came), whose own Tab handling would move the focus
            // straight out of a box focused in the same frame (live, focused window, 2026-12-14); for a few frames
            // the box takes it back if that press lands late
            if (_focusFrom >= 0)
            {
                int age = Time.frameCount - _focusFrom;
                if (age >= 1 && !FilterFocused) FfxuKeys.FocusField(_filter);
                if (age >= FocusFrames) _focusFrom = -1;
            }
            if (_version != ModActions.Version) Rebuild(false);
            if (_noteVersion != ModActions.NoteVersion) { _noteVersion = ModActions.NoteVersion; Ui.Text(_note, ModActions.Note); }
        }

        /// <summary>One frame's moves. <paramref name="toggle"/> (Tab) puts the keys in the filter box.</summary>
        internal void Navigate(bool up, bool down, bool confirm, bool toggle)
        {
            if (FilterHasKeys)
            {
                if (confirm || down) { BlurFilter(); if (_rows.Count > 0) Move(0); }
                return;
            }
            if (toggle && _filterOn) { FocusFilter(); return; }
            if ((up || down) && _rows.Count > 0) Move((_cursor + (up ? _rows.Count - 1 : 1)) % _rows.Count);
            if (confirm) Select(_cursor, true);
        }

        /// <summary>Back one step (filter box → list, actions or filter → the mods). False at the mods list: the
        /// menu goes back.</summary>
        internal bool Back()
        {
            if (FilterHasKeys) { BlurFilter(); return true; }
            if (_level == Level.Mods) return false;
            if (_level == Level.Filter) { _filter.SetValueWithoutNotify(""); _filterText = ""; }
            _level = Level.Mods;
            _group = null;
            Rebuild(true);
            Move(Math.Min(_modCursor, Math.Max(0, _rows.Count - 1)));
            return true;
        }

        internal void Select(int row, bool confirm)
        {
            if ((uint)row >= (uint)_rows.Count) return;
            Move(row);
            if (!confirm) return;
            switch (_level)
            {
                case Level.Mods:
                    _modCursor = row;
                    if (row < ModActions.Groups.Count) OpenGroup(ModActions.Groups[row]);
                    break;
                case Level.Actions:
                    if (_group != null && row < _group.Actions.Count) Run(_group, _group.Actions[row]);
                    break;
                case Level.Filter:
                    if (row < _found.Count) Run(_found[row].Group, _found[row].Action);
                    break;
            }
        }

        /// <summary>Tests and the filter box: what the filter says now.</summary>
        internal void SetFilter(string text)
        {
            _filterText = text ?? "";
            Rebuild(true);
        }

        /// <summary>The live self-check: <paramref name="text"/> in the box (drawn) and in force, as typed.</summary>
        internal void TypeFilter(string text)
        {
            _filter.SetValueWithoutNotify(text ?? "");
            SetFilter(text);
        }

        private static void Run(ModActionGroup group, ModAction action)
        {
            int before = ModActions.NoteVersion;
            string why;
            try { why = action.Run?.Invoke(); }
            catch (Exception e) { why = e.Message; Debug.LogException(e); }
            if (why != null) ModActions.SetNote($"{group.Name}: {action.Label}: {why}");
            // the action's own word (a mod toast while the menu is open, ModRuntime.Toast) stays; else what ran
            else if (ModActions.NoteVersion == before) ModActions.SetNote($"{group.Name}: {action.Label}");
        }

        private void OpenGroup(ModActionGroup group)
        {
            _group = group;
            _level = Level.Actions;
            Rebuild(true);
        }

        private void Rebuild(bool resetCursor)
        {
            _version = ModActions.Version;
            var groups = ModActions.Groups;
            bool filterWanted = ModActions.Count > FilterAt;
            if (filterWanted != _filterOn)
            {
                _filterOn = filterWanted;
                Ui.Show(_filter, filterWanted);
                if (!filterWanted) { _filterText = ""; _filter.SetValueWithoutNotify(""); }
            }
            if (_level == Level.Actions && _group != null)
            {
                // the mod's group again after a change (its object is new each publish), or the mods list when it went
                ModActionGroup again = null;
                foreach (var g in groups) if (g.ModId == _group.ModId) { again = g; break; }
                _group = again;
                if (again == null) _level = Level.Mods;
            }
            if (_filterText.Trim().Length > 0) _level = Level.Filter;
            else if (_level == Level.Filter) _level = Level.Mods;
            _rows.Clear(); _counts.Clear();
            string empty = "";
            switch (_level)
            {
                case Level.Mods:
                    foreach (var g in groups)
                    {
                        _rows.Add(g.Name);
                        _counts.Add(CountText(g.Actions.Count));
                    }
                    if (groups.Count == 0)
                        empty = "No mod has added an action. Mods add them with ffxu.menu.action (mod API 12, docs/modding.md); "
                            + "turn mods on in Settings › Mods.";
                    break;
                case Level.Actions:
                    foreach (var a in _group.Actions) { _rows.Add(a.Label); _counts.Add(""); }
                    break;
                case Level.Filter:
                    ModActions.Filter(groups, _filterText, _found);
                    foreach (var (g, a) in _found) { _rows.Add(g.Name + "  ›  " + a.Label); _counts.Add(""); }
                    if (_found.Count == 0) empty = "No action matches \"" + _filterText.Trim() + "\".";
                    break;
            }
            Ui.Text(_empty, empty);
            Ui.Show(_empty, empty.Length > 0);
            if (resetCursor || _cursor >= _rows.Count) _cursor = 0;
            Present();
        }

        private string CountText(int n)
        {
            while (_countTexts.Count <= n) _countTexts.Add(_countTexts.Count == 1 ? "1 action" : _countTexts.Count + " actions");
            return _countTexts[n];
        }

        private void Move(int row)
        {
            _cursor = row;
            Present();
            if (_scroll.panel != null && _list.RowElement(row) is { } e) _scroll.ScrollTo(e);
        }

        private void Present()
        {
            _list.Present(_rows, _rows.Count == 0 ? -1 : _cursor, 0x6d6f64, null, _select, _counts, null);
            Ui.Text(_description, SelectedDescription());
        }

        private string SelectedDescription()
        {
            if ((uint)_cursor >= (uint)_rows.Count) return "";
            switch (_level)
            {
                case Level.Actions: return _group != null && _cursor < _group.Actions.Count ? _group.Actions[_cursor].Description : "";
                case Level.Filter: return _cursor < _found.Count ? _found[_cursor].Action.Description : "";
                default: return "";
            }
        }

        private void FocusFilter()
        {
            if (!_filterOn) return;
            FfxuKeys.SetInputFocusable(_filter, true);
            _focusFrom = Time.frameCount;
        }

        /// <summary>Frames after Tab in which the box (re)takes the keys.</summary>
        private const int FocusFrames = 3;
        private int _focusFrom = -1;

        /// <summary>Tests: the frame passed that hands the box the keys (what <see cref="Tick"/> does a frame on).</summary>
        internal void TickFocusForTest() { if (_focusFrom >= 0) { _focusFrom = Time.frameCount - FocusFrames; Tick(); } }

        private void BlurFilter()
        {
            _focusFrom = -1;
            var focused = _filter.panel?.focusController?.focusedElement as VisualElement;
            if (focused != null && (focused == _filter || _filter.Contains(focused))) focused.Blur();
            FfxuKeys.SetInputFocusable(_filter, false);
        }
    }
}
