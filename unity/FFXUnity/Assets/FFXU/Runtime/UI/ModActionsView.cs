// FFXU (lane B290, mod-actions; API 16 collapsible sections & inline button rows): the Esc menu's Mods page:
// the mods that added actions, each one's actions (with optional collapsible sections and inline button rows),
// and a filter over all of them. Drawn in the menu's page area (Esc › Mods, Settings › Mods › Mod actions).
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The Mods page (<see cref="ModActions"/>): first the mods that have actions, by name, each with its count; a mod
    /// opens its list of actions (plain rows, collapsible sections, and inline button rows); Confirm runs one or toggles
    /// a section, Left/Right picks inline buttons or folds/unfolds a section. With many actions a filter box over the
    /// list finds an action or button by any word of its mod's name, section, label or description (keyboard: Tab or a
    /// click; Esc or Enter leaves it). Every list scrolls, and takes the mouse (hover, click, wheel), the keys and the
    /// pad. Built once; nothing runs while the page is not shown.
    /// </summary>
    internal sealed class ModActionsView
    {
        /// <summary>With more actions than this (all mods together), the filter box shows.</summary>
        internal const int FilterAt = 12;
        internal enum Level { Mods, Actions, Filter, Logs }

        private enum RowKind { SectionHeader, Action, ButtonRow, Toggle }

        private sealed class VisibleRow
        {
            internal RowKind Kind;
            internal ModActionSection Section;
            internal ModAction Action;
            internal string Text = "";
            internal VisualElement Element;
            internal Button[] Buttons;
        }

        private readonly VisualElement _root;
        private readonly TextField _filter;
        private readonly ScrollView _scroll;
        private readonly MenuList _list;
        private readonly VisualElement _rich;
        private readonly Label _empty, _description, _note;
        private readonly ModOutputView _output;
        private readonly Action<int, bool> _select;
        private readonly List<string> _rows = new List<string>(), _counts = new List<string>();
        private readonly List<ModActionMatch> _found = new List<ModActionMatch>();
        private readonly List<string> _countTexts = new List<string>();
        private readonly List<VisibleRow> _visible = new List<VisibleRow>();
        private readonly Dictionary<string, bool> _collapsed = new Dictionary<string, bool>(StringComparer.Ordinal);
        private ModActionGroup _group;
        private Level _level;
        private int _cursor, _buttonCursor, _version = -1, _noteVersion = -1, _modCursor;
        private bool _shown, _filterOn, _richMode;
        private string _filterText = "";
        // lane B415: a row Move() picked before layout ran (fresh expand/filter) re-scrolls on the next Tick
        private VisualElement _rescrollElement;
        private int _rescrollRow;
        /// <summary>Lane B396: Mods › Logs, the last row of the mods list.</summary>
        private readonly ModLogsView _logs;
        internal const string LogsRow = "Logs";
        // lane B435: the page's own Back and Resume (mouse, keys and pad), the last stop of every level's ring
        internal const string BackText = "‹ Back", ResumeText = "Resume";
        private const int NavCount = 2;
        private readonly VisualElement _nav;
        private readonly Button[] _navButtons = new Button[NavCount];
        private bool _navOn;
        private int _navCursor;
        /// The menu goes back a page (the mods list is this page's first one): PauseView's Back.
        internal Action Leave = () => { };
        /// The game goes on: PauseView's Resume.
        internal Action Resume = () => { };

        internal VisualElement Root => _root;
        internal Level Current => _level;
        internal int Cursor => _cursor;
        internal int ButtonCursor => _buttonCursor;
        internal bool IsRichActions => _level == Level.Actions && _richMode;
        internal int RowCount => _level == Level.Logs ? _logs.LineCount : _richMode ? _visible.Count : _rows.Count;
        internal string RowText(int i) => _level == Level.Logs ? _logs.LineText(i) : _richMode
            ? ((uint)i < (uint)_visible.Count ? _visible[i].Text : "")
            : ((uint)i < (uint)_rows.Count ? _rows[i] : "");
        internal string Title => _level == Level.Actions && _group != null ? _group.Name : _level == Level.Logs ? "Mods › Logs" : "Mods";
        internal ModLogsView LogsForTest => _logs;
        internal bool FilterShown => _filterOn;
        internal string Description => _description.text;
        internal string NoteText => _note.text;
        internal bool NoteShownForTest => _note.style.display.value != DisplayStyle.None;
        internal bool OutputShown => _output.Shown;
        internal int OutputLineCount => _output.LineCount;
        internal string OutputLineText(int i) => _output.LineText(i);
        internal bool OutputLineIsError(int i) => _output.LineIsError(i);
        internal void OutputClearForTest() => _output.ClearForTest();
        internal VisualElement OutputForTest => _output.Root;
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
        internal bool OnNav => _shown && _navOn;
        internal int NavCursor => _navCursor;
        internal bool NavFocused(int which) => _navButtons[which].ClassListContains("pc-mod-btn-focused");
        internal IReadOnlyList<Button> NavButtonsForTest => _navButtons;
        internal void PressNavForTest(int which) => PressNav(which);
        internal void HoverNavForTest(int which) => HoverNav(which);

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
            _rich = new VisualElement { name = "pc-mod-actions-rich", pickingMode = PickingMode.Ignore };
            _rich.AddToClassList("pc-mod-rich");
            Ui.Show(_rich, false);
            _scroll.contentContainer.Add(_rich);
            _empty = Ui.Label(_scroll.contentContainer, "ui-copy", "");
            _logs = new ModLogsView(_root);
            _logs.Note = ModActions.SetNote;
            _logs.Moved = () => Ui.Text(_description, _logs.Describe());
            // review of lane B435: the pointer on one of the logs' own controls takes the turn from Back / Resume
            _logs.InnerPointer = () =>
            {
                if (!_shown || !(_navOn || _logs.OuterFocus)) return;
                _navOn = false;
                _logs.OuterFocus = false;
                Present();
            };
            _description = Ui.Label(_root, "ui-copy", "");
            _description.AddToClassList("pc-mods-description");
            _note = Ui.Label(_root, "ui-copy", "");
            _note.AddToClassList("pc-mods-note");
            // lane B422: the output box (a mod's action results, whole), its own element between the rows and the description
            _output = new ModOutputView(_root);
            _root.Insert(_root.IndexOf(_description), _output.Root);
            // lane B435: Back and Resume under every page (the last stop of the ring: Navigate)
            _nav = new VisualElement { name = "pc-mod-nav", pickingMode = PickingMode.Ignore };
            _nav.AddToClassList("pc-mod-nav");
            for (int i = 0; i < NavCount; i++)
            {
                int which = i;
                var button = new Button
                {
                    name = i == NavBack ? "pc-mod-nav-back" : "pc-mod-nav-resume",
                    text = i == NavBack ? BackText : ResumeText,
                    tooltip = i == NavBack
                        ? "Back one page (Esc, the pad's B and the mouse's back button do the same)"
                        : "Close the menu and play on",
                    focusable = false,
                    usageHints = UsageHints.DynamicColor,
                };
                button.AddToClassList("pc-mod-btn");
                button.AddToClassList("pc-mod-nav-btn");
                button.RegisterCallback<PointerEnterEvent>(_ => HoverNav(which));
                button.RegisterCallback<ClickEvent>(e => { PressNav(which); e.StopPropagation(); });
                _navButtons[i] = button;
                _nav.Add(button);
            }
            _root.Add(_nav);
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
            _buttonCursor = 0;
            _navOn = false;
            _level = Level.Mods;
            _group = null;
            _logs.Hide();
            if (ModActions.Groups.Count == 1) OpenGroup(ModActions.Groups[0]);
            else Rebuild(true);
            OptionsPanel.Move(_root, true);
        }

        internal void Hide()
        {
            if (!_shown) return;
            _shown = false;
            _navOn = false;
            _logs.OuterFocus = false;
            _logs.Hide();
            _output.Hide();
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
            // true when this Tick rebuilds the rows: they are fresh, with no layout until this frame's layout pass
            bool rebuilt = _version != ModActions.Version;
            if (rebuilt) Rebuild(false);
            if (_rescrollElement != null)
            {
                // the cursor's row as it is now: a rebuild since the move (a section toggled in the same frame, or the
                // republish handled above) replaced the rows, and the kept one is gone (lane B454: the bare ScrollTo
                // threw on it, the owner's build 208 log)
                VisualElement row = _rescrollRow == _cursor && _scroll.panel != null ? RowElementForTest(_rescrollRow) : null;
                if (rebuilt && row != null)
                    // the new rows have no layout yet: keep it one more Tick, then scroll (below), once
                    _rescrollElement = row;
                else
                {
                    if (row != null) _scroll.ScrollToIfChild(row);
                    _rescrollElement = null;
                }
            }
            if (_level == Level.Logs) _logs.Tick();
            if (_noteVersion != ModActions.NoteVersion) { _noteVersion = ModActions.NoteVersion; Ui.Text(_note, ModActions.Note); }
            // lane B422: the mod's output box, and the one-line note gives way to it
            _output.Tick();
            Ui.Show(_note, !_output.Shown);
        }

        /// <summary>One frame's moves. <paramref name="toggle"/> (Tab) puts the keys in the filter box.</summary>
        internal void Navigate(bool up, bool down, bool confirm, bool toggle) =>
            Navigate(up, down, false, false, confirm, toggle);

        /// <summary>One frame's moves, including Left/Right for inline buttons and section folding.</summary>
        internal void Navigate(bool up, bool down, bool left, bool right, bool confirm, bool toggle)
        {
            if (FilterHasKeys)
            {
                if (confirm || down) { BlurFilter(); if (RowCount > 0) Move(0); }
                return;
            }
            // lane B435: the Back / Resume bar (the ring's last stop): Left / Right choose, Confirm presses, Up and Down
            // go back to the rows (the last row above it, the first row under it)
            if (_navOn)
            {
                if (left || right) { _navCursor = (_navCursor + (right ? 1 : NavCount - 1)) % NavCount; Present(); }
                if (confirm) PressNav(_navCursor);
                else if (up) LeaveNav(true);
                else if (down) LeaveNav(false);
                return;
            }
            if (_level == Level.Logs)
            {
                // the logs' own ring (bar and lines) hands its two ends to the bar: Up off the bar, Down off the last line
                if (up && _logs.OnBar) { EnterNav(NavResume); return; }
                if (down && _logs.OnLastLine) { EnterNav(NavBack); return; }
                _logs.Navigate(up, down, left, right, confirm);
                return;
            }
            if (toggle && _filterOn) { FocusFilter(); return; }
            int count = RowCount;
            if (count == 0)
            {
                // review of lane B435: a page with no row to select (a filter that matches nothing, a mod without an action):
                // its ring is the bar alone, so Up, Down and Confirm go to Back
                if (up || down || confirm) EnterNav(NavBack);
                return;
            }
            if ((up || down) && count > 0)
            {
                if (down && _cursor == count - 1) EnterNav(NavBack);
                else Move((_cursor + (up ? count - 1 : 1)) % count);
            }
            if ((left || right) && _richMode && (uint)_cursor < (uint)_visible.Count)
                StepRowHorizontal(_visible[_cursor], right ? 1 : -1);
            if (confirm) Select(_cursor, true);
        }

        /// <summary>Back one step (filter box → list, actions or filter → the mods). False at the mods list: the
        /// menu goes back.</summary>
        internal bool Back()
        {
            _navOn = false;
            if (FilterHasKeys) { BlurFilter(); return true; }
            if (_level == Level.Mods) return false;
            if (_level == Level.Logs) { _logs.OuterFocus = false; _logs.Hide(); _modCursor = ModActions.Groups.Count; }
            if (_level == Level.Filter) { _filter.SetValueWithoutNotify(""); _filterText = ""; }
            _level = Level.Mods;
            _group = null;
            Rebuild(true);
            Move(Math.Min(_modCursor, Math.Max(0, RowCount - 1)));
            return true;
        }

        internal void Select(int row, bool confirm)
        {
            int count = RowCount;
            if ((uint)row >= (uint)count) return;
            Move(row);
            if (!confirm || _level == Level.Logs) return;
            BlurFilter();
            if (_richMode)
            {
                ActivateRichRow(_visible[row]);
                return;
            }
            switch (_level)
            {
                case Level.Mods:
                    _modCursor = row;
                    if (row < ModActions.Groups.Count) OpenGroup(ModActions.Groups[row]);
                    else OpenLogs();
                    break;
                case Level.Actions:
                    if (_group != null && row < _group.Actions.Count) Run(_group, _group.Actions[row], null);
                    break;
                case Level.Filter:
                    if (row < _found.Count) Run(_found[row].Group, _found[row].Action, _found[row].Button);
                    break;
            }
        }

        /// <summary>Tests: whether <paramref name="sectionId"/> of the open mod is currently collapsed.</summary>
        internal bool IsSectionCollapsed(string sectionId)
        {
            if (_group == null || string.IsNullOrEmpty(sectionId)) return false;
            foreach (var s in _group.Sections)
                if (s.Id == sectionId) return IsCollapsed(_group.ModId, s);
            return false;
        }

        /// <summary>Tests: whether <paramref name="sectionId"/> of the open mod is locked (cheats off).</summary>
        internal bool IsSectionLocked(string sectionId)
        {
            if (_group == null || string.IsNullOrEmpty(sectionId)) return false;
            foreach (var s in _group.Sections)
                if (s.Id == sectionId) return s.Locked;
            return false;
        }

        /// <summary>Tests: clicks button <paramref name="buttonIndex"/> of rich row <paramref name="row"/>.</summary>
        internal bool ClickButtonForTest(int row, int buttonIndex) => ClickInlineButton(row, buttonIndex);

        private bool ClickInlineButton(int row, int buttonIndex)
        {
            if (!_richMode || (uint)row >= (uint)_visible.Count) return false;
            var r = _visible[row];
            if (r.Kind != RowKind.ButtonRow || r.Action == null || (uint)buttonIndex >= (uint)r.Action.Buttons.Count) return false;
            BlurFilter();
            _cursor = row;
            _buttonCursor = buttonIndex;
            Present();
            if (_group != null) Run(_group, r.Action, r.Action.Buttons[buttonIndex]);
            return true;
        }

        /// <summary>Tests: the inline buttons of rich row <paramref name="row"/> (empty if not a button row).</summary>
        internal IReadOnlyList<Button> RowButtonsForTest(int row)
        {
            if (!_richMode || (uint)row >= (uint)_visible.Count || _visible[row].Buttons == null) return Array.Empty<Button>();
            return _visible[row].Buttons;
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

        private static void Run(ModActionGroup group, ModAction action, ModActionButton button)
        {
            int before = ModActions.NoteVersion, outputBefore = ModActions.OutputVersion;
            string label = button != null ? $"{action.Label}: {button.Label}" : action.Label;
            Func<string> fn = button != null ? button.Run : action.Run;
            string why;
            try { why = fn?.Invoke(); }
            catch (Exception e) { why = e.Message; Debug.LogException(e); }
            if (why != null) ModActions.SetNote($"{group.Name}: {label}: {why}");
            // the action's own word (a mod toast while the menu is open, ModRuntime.Toast) stays; else what ran
            else if (ModActions.NoteVersion == before) ModActions.SetNote($"{group.Name}: {label}");
            // lane B422: the same in the mod's output box (ModOutputView): its own word (a toast while the menu is open), else
            // what ran. What went wrong after a toast takes that toast's line's place, so one action leaves one line.
            bool toasted = ModActions.OutputVersion != outputBefore;
            if (why != null)
            {
                if (toasted) ModActions.ReplaceLastOutput(group.ModId, $"{label}: {why}", true);
                else ModActions.AddOutput(group.ModId, $"{label}: {why}", true);
            }
            else if (!toasted) ModActions.AddOutput(group.ModId, label, false);
        }

        private void OpenGroup(ModActionGroup group)
        {
            _group = group;
            _level = Level.Actions;
            _buttonCursor = 0;
            Rebuild(true);
        }

        /// <summary>Lane B396: Mods › Logs, the mods' last lines.</summary>
        internal void OpenLogs()
        {
            BlurFilter();
            _level = Level.Logs;
            _group = null;
            Rebuild(true);
            _logs.Open();
            Ui.Text(_description, _logs.Describe());
        }

        private static bool NeedsRichLayout(ModActionGroup group)
        {
            if (group == null) return false;
            if (group.Sections.Count > 0) return true;
            for (int i = 0; i < group.Actions.Count; i++)
                if (group.Actions[i].Buttons.Count > 0 || group.Actions[i].Toggle) return true;
            return false;
        }

        private string SectionKey(string modId, string sectionId) => modId + "\0" + sectionId;

        private bool IsCollapsed(string modId, ModActionSection section)
        {
            if (section.Locked) return true;
            string key = SectionKey(modId, section.Id);
            return _collapsed.TryGetValue(key, out bool val) ? val : section.Collapsed;
        }

        private void SetCollapsed(string modId, ModActionSection section, bool collapsed)
        {
            if (section.Locked) return;
            _collapsed[SectionKey(modId, section.Id)] = collapsed;
            Rebuild(false);
        }

        private static void NoteSectionLocked(ModActionGroup group, ModActionSection section)
        {
            ModActions.SetNote($"{group.Name}: {section.Label}: cheat mods are off (Settings › Mods › Allow cheat mods)");
        }

        private void StepRowHorizontal(VisibleRow row, int dir)
        {
            if (row.Kind == RowKind.SectionHeader && row.Section != null && _group != null)
            {
                if (row.Section.Locked)
                {
                    if (dir > 0) NoteSectionLocked(_group, row.Section);
                    return;
                }
                bool collapsed = IsCollapsed(_group.ModId, row.Section);
                if (dir > 0 && collapsed) SetCollapsed(_group.ModId, row.Section, false);
                else if (dir < 0 && !collapsed) SetCollapsed(_group.ModId, row.Section, true);
                return;
            }
            if (row.Kind == RowKind.ButtonRow && row.Action != null && row.Action.Buttons.Count > 1)
            {
                int n = row.Action.Buttons.Count;
                int cur = Math.Max(0, Math.Min(n - 1, _buttonCursor));
                _buttonCursor = (cur + (dir > 0 ? 1 : n - 1)) % n;
                Present();
            }
        }

        private void ActivateRichRow(VisibleRow row)
        {
            if (_group == null) return;
            switch (row.Kind)
            {
                case RowKind.SectionHeader:
                    if (row.Section != null)
                    {
                        if (row.Section.Locked) NoteSectionLocked(_group, row.Section);
                        else SetCollapsed(_group.ModId, row.Section, !IsCollapsed(_group.ModId, row.Section));
                    }
                    break;
                case RowKind.Action:
                case RowKind.Toggle:
                    if (row.Action != null) Run(_group, row.Action, null);
                    break;
                case RowKind.ButtonRow:
                    if (row.Action != null && row.Action.Buttons.Count > 0)
                    {
                        int idx = Math.Max(0, Math.Min(row.Action.Buttons.Count - 1, _buttonCursor));
                        Run(_group, row.Action, row.Action.Buttons[idx]);
                    }
                    break;
            }
        }

        private void Rebuild(bool resetCursor)
        {
            _version = ModActions.Version;
            var groups = ModActions.Groups;
            bool filterWanted = ModActions.Count > FilterAt;
            if (filterWanted != _filterOn)
            {
                _filterOn = filterWanted;
                if (!filterWanted) { BlurFilter(); _filterText = ""; _filter.SetValueWithoutNotify(""); }
            }
            Ui.Show(_filter, _filterOn && _level != Level.Logs);
            bool logs = _level == Level.Logs;
            Ui.Show(_scroll, !logs);
            if (logs)
            {
                // the Logs page keeps itself (ModLogsView); a republish of the mods' actions leaves it be
                _rows.Clear();
                _counts.Clear();
                return;
            }
            if (_level == Level.Actions && _group != null)
            {
                // the mod's group again after a change (its object is new each publish), or the mods list when it went
                ModActionGroup again = null;
                foreach (var g in groups) if (g.ModId == _group.ModId) { again = g; break; }
                _group = again;
                if (again == null) _level = Level.Mods;
            }
            // lane B422: the mod's output box on its own page only
            if (_level == Level.Actions && _group != null) _output.Show(_group.ModId);
            else _output.Hide();
            Ui.Show(_note, !_output.Shown);
            if (_filterText.Trim().Length > 0) _level = Level.Filter;
            else if (_level == Level.Filter) _level = Level.Mods;

            _richMode = _level == Level.Actions && NeedsRichLayout(_group);
            Ui.Show(_list.Root, !_richMode);
            Ui.Show(_rich, _richMode);

            _rows.Clear();
            _counts.Clear();
            _visible.Clear();
            _rich.Clear();
            string empty = "";

            if (_richMode)
            {
                BuildRichActions(_group);
            }
            else
            {
                switch (_level)
                {
                    case Level.Mods:
                        foreach (var g in groups)
                        {
                            _rows.Add(g.Name);
                            _counts.Add(CountText(g.ActionCount));
                        }
                        // lane B396: the mods' log, always last (a mod stopped for its budget says "see Mods › Logs")
                        _rows.Add(LogsRow);
                        _counts.Add("");
                        if (groups.Count == 0)
                            empty = "No mod has added an action. Mods add them with ffxu.menu.action (mod API 12, docs/modding.md); "
                                + "turn mods on in Settings › Mods.";
                        break;
                    case Level.Actions:
                        foreach (var a in _group.Actions) { _rows.Add(a.Label); _counts.Add(""); }
                        break;
                    case Level.Filter:
                        ModActions.FilterItems(groups, _filterText, _found);
                        foreach (var m in _found) { _rows.Add(m.DisplayLabel); _counts.Add(""); }
                        if (_found.Count == 0)
                            empty = ModActions.HasLockedMatch(groups, _filterText)
                                ? "No unlocked action matches \"" + _filterText.Trim() + "\" (cheat mods are off in Settings › Mods)."
                                : "No action matches \"" + _filterText.Trim() + "\".";
                        break;
                }
            }
            Ui.Text(_empty, empty);
            Ui.Show(_empty, empty.Length > 0);
            int count = RowCount;
            bool backToStart = resetCursor || _cursor >= count;
            if (backToStart) _cursor = 0;
            Present();
            // lane B446: the scroll view keeps its offset through a rebuild, so a list that starts again on its first
            // row (a filter typed over a scrolled list, a page opened over a scrolled one) showed its middle: the next
            // Tick brings the first row into view
            if (backToStart && _scroll.panel != null)
            {
                VisualElement first = RowElementForTest(0);
                if (first != null) { _rescrollElement = first; _rescrollRow = 0; }
            }
        }

        private void BuildRichActions(ModActionGroup group)
        {
            var knownSections = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in group.Sections) knownSections.Add(s.Id);

            // 1. Unsectioned actions first (or actions whose section was removed/undeclared).
            foreach (var a in group.Actions)
                if (string.IsNullOrEmpty(a.SectionId) || !knownSections.Contains(a.SectionId))
                    AddRichActionRow(a, false);

            // 2. Declared sections in registration order, each with its header and (when expanded) its actions.
            foreach (var section in group.Sections)
            {
                int actionCount = 0;
                foreach (var a in group.Actions)
                    if (a.SectionId == section.Id) actionCount += a.ActionCount;
                if (actionCount == 0) continue;

                bool collapsed = IsCollapsed(group.ModId, section);
                AddSectionHeaderRow(section, collapsed, actionCount);
                if (!collapsed)
                {
                    foreach (var a in group.Actions)
                        if (a.SectionId == section.Id)
                            AddRichActionRow(a, true);
                }
            }
        }

        private void AddSectionHeaderRow(ModActionSection section, bool collapsed, int actionCount)
        {
            int rowIndex = _visible.Count;
            var header = new VisualElement { name = "mod-section-" + section.Id };
            header.AddToClassList("pc-mod-section");
            if (collapsed) header.AddToClassList("pc-mod-section-collapsed");
            if (section.Locked) header.AddToClassList("pc-mod-section-locked");

            string glyph = collapsed ? "▸ " : "▾ ";
            var title = new Label(glyph + section.Label) { enableRichText = false, pickingMode = PickingMode.Ignore };
            title.AddToClassList("pc-mod-section-title");
            header.Add(title);

            var badge = new Label(section.Locked ? "Cheats off" : CountText(actionCount)) { enableRichText = false, pickingMode = PickingMode.Ignore };
            badge.AddToClassList("pc-mod-section-count");
            header.Add(badge);

            header.RegisterCallback<PointerMoveEvent>(e => PointerOnRow(e, rowIndex));
            header.RegisterCallback<ClickEvent>(e =>
            {
                Select(rowIndex, true);
                e.StopPropagation();
            });
            FfxuKeys.DisableFocusRecursive(header);
            _rich.Add(header);

            _visible.Add(new VisibleRow
            {
                Kind = RowKind.SectionHeader,
                Section = section,
                Text = glyph + section.Label,
                Element = header,
            });
        }

        private void AddRichActionRow(ModAction action, bool inSection)
        {
            int rowIndex = _visible.Count;
            if (action.Buttons.Count > 0)
            {
                var row = new VisualElement { name = "mod-row-" + action.Id };
                row.AddToClassList("pc-mod-btn-row");
                if (inSection) row.AddToClassList("pc-mod-in-section");

                var name = new Label(action.Label) { enableRichText = false, pickingMode = PickingMode.Ignore };
                name.AddToClassList("pc-mod-btn-name");
                row.Add(name);

                var line = new VisualElement { pickingMode = PickingMode.Ignore };
                line.AddToClassList("pc-mod-btn-line");
                row.Add(line);

                var buttons = new Button[action.Buttons.Count];
                for (int i = 0; i < action.Buttons.Count; i++)
                {
                    int btnIdx = i;
                    var b = action.Buttons[i];
                    var btn = new Button { text = b.Label, tooltip = string.IsNullOrEmpty(b.Description) ? action.Description : b.Description, focusable = false, usageHints = UsageHints.DynamicColor };
                    btn.AddToClassList("pc-mod-btn");
                    btn.RegisterCallback<PointerMoveEvent>(e => { if (e.pointerType == UnityEngine.UIElements.PointerType.mouse) PointButton(rowIndex, btnIdx); });
                    btn.RegisterCallback<ClickEvent>(e =>
                    {
                        ClickInlineButton(rowIndex, btnIdx);
                        e.StopPropagation();
                    });
                    line.Add(btn);
                    buttons[i] = btn;
                }

                row.RegisterCallback<PointerMoveEvent>(e => PointerOnRow(e, rowIndex));
                FfxuKeys.DisableFocusRecursive(row);
                _rich.Add(row);

                _visible.Add(new VisibleRow
                {
                    Kind = RowKind.ButtonRow,
                    Action = action,
                    Text = action.Label,
                    Element = row,
                    Buttons = buttons,
                });
            }
            else
            {
                // lane B422 (API 35): a checkbox row (ffxu.menu.toggle) is an action row with a drawn box and its tick
                var row = new VisualElement { name = action.Toggle ? "mod-toggle-" + action.Id : "mod-action-" + action.Id };
                row.AddToClassList("pc-mod-action-row");
                if (action.Toggle)
                {
                    row.AddToClassList("pc-mod-toggle");
                    if (action.Checked) row.AddToClassList("pc-mod-toggle-on");
                    var box = new VisualElement { name = "pc-mod-toggle-box", pickingMode = PickingMode.Ignore };
                    box.AddToClassList("pc-mod-toggle-box");
                    var mark = new VisualElement { name = "pc-mod-toggle-mark", pickingMode = PickingMode.Ignore };
                    mark.AddToClassList("pc-mod-toggle-mark");
                    mark.style.display = action.Checked ? DisplayStyle.Flex : DisplayStyle.None;
                    box.Add(mark);
                    row.Add(box);
                }
                if (inSection) row.AddToClassList("pc-mod-in-section");

                var label = new Label(action.Label) { enableRichText = false, pickingMode = PickingMode.Ignore };
                label.AddToClassList("pc-mod-action-label");
                row.Add(label);

                row.RegisterCallback<PointerMoveEvent>(e => PointerOnRow(e, rowIndex));
                row.RegisterCallback<ClickEvent>(e =>
                {
                    Select(rowIndex, true);
                    e.StopPropagation();
                });
                FfxuKeys.DisableFocusRecursive(row);
                _rich.Add(row);

                _visible.Add(new VisibleRow
                {
                    Kind = action.Toggle ? RowKind.Toggle : RowKind.Action,
                    Action = action,
                    Text = action.Toggle ? (action.Checked ? "[x] " : "[ ] ") + action.Label : action.Label,
                    Element = row,
                });
            }
        }

        private string CountText(int n)
        {
            while (_countTexts.Count <= n) _countTexts.Add(_countTexts.Count == 1 ? "1 action" : _countTexts.Count + " actions");
            return _countTexts[n];
        }

        private void Move(int row)
        {
            _navOn = false;
            _cursor = row;
            Present();
            if (_scroll.panel == null) return;
            VisualElement e = RowElementForTest(row);
            if (e != null)
            {
                _scroll.ScrollToIfChild(e);
                // lane B415: rows built this frame (section expand, filter) have no layout yet, so the
                // ScrollTo above can no-op and the selected row stays half-clipped; queue a re-scroll for
                // the next Tick, once layout has run (Tick follows the row's current element, should a rebuild have
                // replaced this one by then: lane B454)
                _rescrollElement = e;
                _rescrollRow = row;
            }
        }

        private void Present()
        {
            for (int i = 0; i < NavCount; i++)
                _navButtons[i].EnableInClassList("pc-mod-btn-focused", _navOn && i == _navCursor);
            if (_level == Level.Logs)
            {
                if (_navOn) Ui.Text(_description, NavDescription());
                return;
            }
            if (_richMode)
            {
                for (int i = 0; i < _visible.Count; i++)
                {
                    bool selected = i == _cursor && !_navOn;
                    var v = _visible[i];
                    v.Element.EnableInClassList("ui-row-selected", selected);
                    if (v.Buttons != null && v.Buttons.Length > 0)
                    {
                        int focusIdx = selected ? Math.Max(0, Math.Min(v.Buttons.Length - 1, _buttonCursor)) : -1;
                        for (int b = 0; b < v.Buttons.Length; b++)
                            v.Buttons[b].EnableInClassList("pc-mod-btn-focused", b == focusIdx);
                    }
                }
            }
            else
            {
                _list.Present(_rows, _navOn || _rows.Count == 0 ? -1 : _cursor, 0x6d6f64, null, _select, _counts, null);
            }
            Ui.Text(_description, _navOn ? NavDescription() : SelectedDescription());
        }

        private string SelectedDescription()
        {
            int count = RowCount;
            if ((uint)_cursor >= (uint)count) return "";
            if (_richMode)
            {
                var r = _visible[_cursor];
                switch (r.Kind)
                {
                    case RowKind.SectionHeader:
                        return r.Section != null ? r.Section.Description : "";
                    case RowKind.Action:
                    case RowKind.Toggle:
                        return r.Action != null ? r.Action.Description : "";
                    case RowKind.ButtonRow:
                        if (r.Action == null || r.Action.Buttons.Count == 0) return "";
                        int idx = Math.Max(0, Math.Min(r.Action.Buttons.Count - 1, _buttonCursor));
                        string bDesc = r.Action.Buttons[idx].Description;
                        return !string.IsNullOrEmpty(bDesc) ? bDesc : r.Action.Description;
                    default:
                        return "";
                }
            }
            switch (_level)
            {
                case Level.Mods: return _cursor == ModActions.Groups.Count
                    ? "The mods' last lines: what they wrote, their errors and why one was stopped (Copy, Clear, by mod)." : "";
                case Level.Actions: return _group != null && _cursor < _group.Actions.Count ? _group.Actions[_cursor].Description : "";
                case Level.Filter: return _cursor < _found.Count ? _found[_cursor].Description : "";
                default: return "";
            }
        }

        /* Lane B435 (the owner, 2026-12-16: "these menus need a way to navigate back with the mouse (and ultimately
           resume the game)"): every Mods page ends in a Back / Resume bar, the last stop of the page's ring. The mouse
           clicks it; the keys and the pad reach it with Down past the last row (Logs: Up off its bar, Down off its last
           line), choose with Left / Right and press with Confirm. Back at the mods list is the menu's own Back (PauseView);
           Resume closes the menu. */
        private const int NavBack = 0, NavResume = 1;

        private void EnterNav(int which)
        {
            _navOn = true;
            _navCursor = which;
            _logs.OuterFocus = _level == Level.Logs;
            if (_level == Level.Logs) _logs.Refresh();
            Present();
        }

        /// <param name="up">True: Up left the bar for the last row or line; false: Down left it for the first ones.</param>
        private void LeaveNav(bool up)
        {
            _navOn = false;
            if (_level != Level.Logs) { Move(up ? Math.Max(0, RowCount - 1) : 0); return; }
            _logs.OuterFocus = false;
            if (up) _logs.SelectLastLine();
            else _logs.SelectBar(_logs.BarCursor);
        }

        /// <summary>
        /// Lane B446: the pointer itself moved over rich row <paramref name="row"/> (a section header, an action row, a
        /// button row). Only a move picks: UI Toolkit also sends an enter, with no move, to each row that scrolls under a
        /// pointer standing still on the list (the owner's build 203: four Down presses went "thrust kick, stone breath,
        /// aqua breath, doom, stone breath", the cursor jumping back to the row that came under the pointer). The plain
        /// list's rows have had the same rule since lane B21 (MenuList). A pen or a finger has no hover.
        /// </summary>
        private void PointerOnRow(IPointerEvent e, int row)
        {
            if (e.pointerType == UnityEngine.UIElements.PointerType.mouse) HoverRow(row);
        }

        /// <summary>Lane B446: the pointer itself moved onto inline button <paramref name="button"/> of rich row
        /// <paramref name="row"/>: the row and that button take the turn (a move only, as <see cref="PointerOnRow"/>).</summary>
        private void PointButton(int row, int button)
        {
            if (_navOn || _cursor != row || _buttonCursor != button)
            {
                _navOn = false;
                _cursor = row;
                _buttonCursor = button;
                Present();
            }
        }

        /// <summary>
        /// Review of lane B435: the pointer entered row <paramref name="row"/>. The row takes the turn unless it is the
        /// cursor's row and the bar is off (the plain list's rows always had that rule; a rich row's own handler skipped it
        /// while the row held the cursor, so the bar stayed lit over the row the pointer was on, and Enter pressed the bar).
        /// </summary>
        private void HoverRow(int row)
        {
            if (!_shown || (!_navOn && _cursor == row)) return;
            Move(row);
        }

        internal void HoverRowForTest(int row) => HoverRow(row);

        private void HoverNav(int which)
        {
            if (!_shown || (_navOn && _navCursor == which)) return;
            EnterNav(which);
        }

        private void PressNav(int which)
        {
            if (!_shown) return;
            if (which == NavBack) { if (!Back()) Leave(); }
            else { _navOn = false; Resume(); }
        }

        private string NavDescription() => _navCursor == NavBack
            ? _level == Level.Mods
                ? "Back to the PC menu. Esc, the pad's B and the mouse's back button do the same."
                : "Back to the mods list. Esc, the pad's B and the mouse's back button do the same."
            : "Resume: close the menu and play on.";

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

        /// <summary>Tests: the page's scroll view (B415: a selected row must land fully inside its viewport).</summary>
        internal ScrollView ScrollForTest => _scroll;

        /// <summary>Tests: the description and the status line under the list (lane B446: both keep one height).</summary>
        internal VisualElement DescriptionElementForTest => _description;
        internal VisualElement NoteElementForTest => _note;

        /// <summary>Tests: row <paramref name="row"/>'s list element (B415 scroll check; Tick's re-scroll finds the
        /// row's current element through it too).</summary>
        internal VisualElement RowElementForTest(int row) => _richMode
            ? ((uint)row < (uint)_visible.Count ? _visible[row].Element : null)
            : _list.RowElement(row);

        /// <summary>Tests: whether a move's deferred re-scroll is still queued (B415: the next Tick runs it,
        /// once).</summary>
        internal bool RescrollQueuedForTest => _rescrollElement != null;

        /// <summary>Tests: expands or collapses <paramref name="sectionId"/> of the open mod through the same rule a
        /// press takes (a locked section refuses here as it does for the player).</summary>
        internal bool SetSectionCollapsedForTest(string sectionId, bool collapsed)
        {
            if (_group == null || string.IsNullOrEmpty(sectionId)) return false;
            foreach (var s in _group.Sections)
                if (s.Id == sectionId) { SetCollapsed(_group.ModId, s, collapsed); return true; }
            return false;
        }

        private void BlurFilter()
        {
            _focusFrom = -1;
            var focused = _filter.panel?.focusController?.focusedElement as VisualElement;
            if (focused != null && (focused == _filter || _filter.Contains(focused))) focused.Blur();
            FfxuKeys.SetInputFocusable(_filter, false);
        }
    }
}
