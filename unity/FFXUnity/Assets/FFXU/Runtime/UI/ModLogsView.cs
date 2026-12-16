// FFXU (lane B396, primer-scan-budget): Esc › Mods › Logs, the mods' last lines (ModLogBook): newest last, a mod filter,
// Copy, Clear and Open log folder; the mouse, the keys and the pad; the look of the other Mods pages.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The Logs page of the Esc menu's Mods page: one line a log line (<c>time · mod · text</c>, errors in the error
    /// colour), newest last, in a scroll view that follows the newest line unless the player scrolled up. A bar above it:
    /// the mod filter (All, or one mod), Copy, Clear, Open log folder. Up/Down move along the lines, Left/Right along the
    /// bar, Confirm presses a bar button (the filter steps to the next mod). Rebuilt only while shown and only
    /// when the log moved (<see cref="ModLogBook.Version"/>); its line elements are kept and reused.
    /// </summary>
    internal sealed class ModLogsView
    {
        /// <summary>The bar's buttons, left to right.</summary>
        internal enum Bar { Filter, Copy, Clear, Folder }
        private const int BarCount = 4;

        private readonly VisualElement _root, _bar;
        private readonly ScrollView _scroll;
        private readonly Label _empty;
        private readonly Button[] _buttons = new Button[BarCount];
        private readonly string[] _tips;
        private readonly List<Label> _lines = new List<Label>();
        private readonly List<int> _shownLines = new List<int>();
        private readonly List<string> _modIds = new List<string>(), _modNames = new List<string>();
        private string _filterId = "";
        private int _version = -1, _barCursor, _lineCursor = -1;
        private bool _shown, _follow = true;

        /// <summary>What Copy puts on the clipboard (tests replace it).</summary>
        internal Action<string> CopyText = text => GUIUtility.systemCopyBuffer = text;
        /// <summary>What Open log folder opens: the folder, or null where there is none to open (tests replace it).</summary>
        internal Func<string> LogFolder = DefaultLogFolder;
        /// <summary>Opens a folder in the desktop's file manager (tests replace it).</summary>
        internal Action<string> OpenFolder = folder => Application.OpenURL("file://" + folder);
        /// <summary>The page's own short note (Copy, Clear, Open log folder), under the list.</summary>
        internal Action<string> Note = _ => { };
        /// <summary>The cursor moved: the page's description line follows (<see cref="Describe"/>).</summary>
        internal Action Moved = () => { };
        /// <summary>Review of lane B435: the pointer took one of this view's own controls (a bar button, a line): the page
        /// gives them the turn back.</summary>
        internal Action InnerPointer = () => { };

        /// <summary>What the cursor is on, for the description line under the page.</summary>
        internal string Describe() => _lineCursor >= 0
            ? "Up/Down move along the lines; Up from the first goes back to the buttons."
            : _tips[_barCursor];

        internal VisualElement Root => _root;
        internal bool Shown => _shown;
        internal int LineCount => _shownLines.Count;
        internal string LineText(int i) => (uint)i < (uint)_shownLines.Count ? _lines[i].text : "";
        internal bool LineIsError(int i) => (uint)i < (uint)_shownLines.Count && _lines[i].ClassListContains("pc-mod-log-error");
        internal string FilterLabel => _buttons[(int)Bar.Filter].text;
        internal Bar BarCursor => (Bar)_barCursor;
        /// <summary>Lane B435: the cursor is on the bar, not on a line.</summary>
        internal bool OnBar => _lineCursor < 0;
        /// <summary>Lane B435: the cursor is on the last line shown (of the bar too when there is no line).</summary>
        internal bool OnLastLine => _lineCursor < 0 ? _shownLines.Count == 0 : _lineCursor == _shownLines.Count - 1;
        /// <summary>
        /// Lane B435: set by the page while its Back / Resume bar has the turn: then no bar button and no line is
        /// highlighted.
        /// </summary>
        internal bool OuterFocus { get; set; }
        /// <summary>The line the cursor is on (-1: on the bar).</summary>
        internal int LineCursor => _lineCursor;
        internal bool Following => _follow;
        internal bool BarFocused(Bar bar) => _buttons[(int)bar].ClassListContains("pc-mod-btn-focused");
        internal bool LineFocused(int i) => (uint)i < (uint)_lines.Count && _lines[i].ClassListContains("ui-row-selected");

        internal ModLogsView(VisualElement parent)
        {
            _root = new VisualElement { name = "pc-mod-logs", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("pc-mod-logs");
            parent.Add(_root);
            _bar = new VisualElement { name = "pc-mod-logs-bar", pickingMode = PickingMode.Ignore };
            _bar.AddToClassList("pc-mod-logs-bar");
            _root.Add(_bar);
            string[] labels = { "All mods", "Copy", "Clear", "Open log folder" };
            _tips = new[]
            {
                "Show every mod's lines, or one mod's: Confirm or a click steps to the next mod.",
                "Copy the lines shown to the clipboard.",
                "Clear the log (lines from now on still come).",
                "Open the folder of FFXU's log file (Player.log), where every mod line is too.",
            };
            for (int i = 0; i < BarCount; i++)
            {
                int index = i;
                var b = new Button { text = labels[i], tooltip = _tips[i], focusable = false };
                b.AddToClassList("pc-mod-btn");
                b.RegisterCallback<PointerEnterEvent>(_ => HoverBar(index));
                b.RegisterCallback<ClickEvent>(e => { _barCursor = index; _lineCursor = -1; Press((Bar)index, 1); e.StopPropagation(); });
                _bar.Add(b);
                _buttons[i] = b;
            }
            _scroll = new ScrollView();
            _scroll.AddToClassList("pc-settings-scroll");
            _scroll.AddToClassList("pc-mods-scroll");
            _scroll.AddToClassList("pc-mod-logs-scroll");
            FfxuKeys.DisableFocusRecursive(_scroll);
            // the wheel or a drag up stops following the newest line; back at the bottom, it follows again
            _scroll.verticalScroller.valueChanged += v => _follow = v >= _scroll.verticalScroller.highValue - 1f;
            _scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => FollowNewest());
            _root.Add(_scroll);
            _empty = Ui.Label(_scroll.contentContainer, "ui-copy", "");
            Ui.Show(_root, false);
        }

        internal void Open()
        {
            _shown = true;
            _barCursor = 0;
            _lineCursor = -1;
            _follow = true;
            _version = -1;
            Ui.Show(_root, true);
            Tick();
        }

        internal void Hide()
        {
            if (!_shown) return;
            _shown = false;
            Ui.Show(_root, false);
        }

        /// <summary>The page's frame while shown: rebuilt only when a line came or went.</summary>
        internal void Tick()
        {
            if (!_shown || _version == ModLogBook.Version) return;
            Rebuild();
        }

        /// <summary>One frame's moves.</summary>
        internal void Navigate(bool up, bool down, bool left, bool right, bool confirm)
        {
            if (up)
            {
                if (_lineCursor > 0) _lineCursor--;
                else if (_lineCursor == 0) _lineCursor = -1;
                else if (_shownLines.Count > 0) _lineCursor = _shownLines.Count - 1;
                _follow = _lineCursor < 0 || _lineCursor == _shownLines.Count - 1;
                Present();
                ScrollToCursor();
            }
            else if (down)
            {
                if (_lineCursor < 0) _lineCursor = _shownLines.Count > 0 ? 0 : -1;
                else if (_lineCursor < _shownLines.Count - 1) _lineCursor++;
                else _lineCursor = -1;
                _follow = _lineCursor < 0 || _lineCursor == _shownLines.Count - 1;
                Present();
                ScrollToCursor();
            }
            if (_lineCursor < 0 && (left || right))
            {
                _barCursor = (_barCursor + (right ? 1 : BarCount - 1)) % BarCount;
                Present();
            }
            if (confirm && _lineCursor < 0) Press((Bar)_barCursor, 1);
        }

        /// <summary>Review of lane B435: the pointer entered bar button <paramref name="index"/>.</summary>
        private void HoverBar(int index) { InnerPointer(); _barCursor = index; _lineCursor = -1; Present(); }

        /// <summary>Review of lane B435: the pointer went down on line <paramref name="index"/>.</summary>
        private void PointLine(int index) { InnerPointer(); _lineCursor = index; Present(); }

        internal void HoverBarForTest(int index) => HoverBar(index);
        internal void PointLineForTest(int index) => PointLine(index);

        /// <summary>Moves the bar's cursor (tests).</summary>
        internal void SelectBar(Bar bar) { _barCursor = (int)bar; _lineCursor = -1; Present(); }

        /// <summary>
        /// Lane B435: the cursor to the last line shown (the page's Back / Resume bar hands it back going up); it stays
        /// on the bar when there is no line.
        /// </summary>
        internal void SelectLastLine()
        {
            _lineCursor = _shownLines.Count > 0 ? _shownLines.Count - 1 : -1;
            _follow = true;
            Present();
            ScrollToCursor();
        }

        /// <summary>Lane B435: draws the cursor again (the page's Back / Resume bar took or gave back the turn).</summary>
        internal void Refresh() => Present();

        internal void Press(Bar bar, int step)
        {
            switch (bar)
            {
                case Bar.Filter:
                    StepFilter(step);
                    break;
                case Bar.Copy:
                    string text = ModLogBook.Text(_filterId);
                    CopyText(text);
                    Note(text.Length == 0 ? "Nothing to copy." : $"Copied {_shownLines.Count} line{(_shownLines.Count == 1 ? "" : "s")}.");
                    break;
                case Bar.Clear:
                    ModLogBook.Clear();
                    _filterId = "";
                    Note("The mods' log was cleared.");
                    Rebuild();
                    break;
                case Bar.Folder:
                    string folder = LogFolder();
                    if (string.IsNullOrEmpty(folder)) Note("There is no log folder to open here.");
                    else { OpenFolder(folder); Note("Opened " + folder); }
                    break;
            }
            Present();
        }

        private void StepFilter(int step)
        {
            ModLogBook.Mods(_modIds, _modNames);
            int at = string.IsNullOrEmpty(_filterId) ? -1 : _modIds.IndexOf(_filterId);
            int count = _modIds.Count + 1; // All, then each mod
            int next = ((at + 1 + step) % count + count) % count - 1;
            _filterId = next < 0 ? "" : _modIds[next];
            _follow = true;
            _lineCursor = -1;
            Rebuild();
        }

        private void Rebuild()
        {
            _version = ModLogBook.Version;
            ModLogBook.Mods(_modIds, _modNames);
            if (_filterId.Length > 0 && !_modIds.Contains(_filterId)) _filterId = "";
            int named = _filterId.Length > 0 ? _modIds.IndexOf(_filterId) : -1;
            _buttons[(int)Bar.Filter].text = named >= 0 ? "Mod: " + _modNames[named] : "All mods";
            ModLogBook.Filter(_filterId, _shownLines);
            // the line elements are kept: a rebuild sets the texts of those it needs and hides the rest
            while (_lines.Count < _shownLines.Count)
            {
                var label = new Label { enableRichText = false, pickingMode = PickingMode.Position };
                label.AddToClassList("pc-mod-log-line");
                int index = _lines.Count;
                label.RegisterCallback<PointerDownEvent>(_ => PointLine(index));
                _scroll.contentContainer.Add(label);
                _lines.Add(label);
            }
            for (int i = 0; i < _lines.Count; i++)
            {
                var label = _lines[i];
                bool used = i < _shownLines.Count;
                Ui.Show(label, used);
                if (!used) continue;
                Ui.Text(label, ModLogBook.Formatted(_shownLines[i]));
                label.EnableInClassList("pc-mod-log-error", ModLogBook.Get(_shownLines[i]).Error);
            }
            if (_lineCursor >= _shownLines.Count) _lineCursor = _shownLines.Count - 1;
            string empty = _shownLines.Count > 0 ? "" : ModLogBook.Count == 0
                ? "No mod has written a line yet. Mods write here with ffxu.log and print; their errors land here too."
                : "This mod has no line in the log.";
            Ui.Text(_empty, empty);
            Ui.Show(_empty, empty.Length > 0);
            Present();
        }

        /// <summary>Following: the newest line in view once the lines are laid out (a rebuild's lines have no size yet).</summary>
        private void FollowNewest()
        {
            if (!_follow) return;
            var bar = _scroll.verticalScroller;
            if (bar.value < bar.highValue) bar.value = bar.highValue;
        }

        private void Present()
        {
            for (int i = 0; i < BarCount; i++)
                _buttons[i].EnableInClassList("pc-mod-btn-focused", !OuterFocus && _lineCursor < 0 && i == _barCursor);
            for (int i = 0; i < _shownLines.Count; i++)
                _lines[i].EnableInClassList("ui-row-selected", !OuterFocus && i == _lineCursor);
            Moved();
        }

        private void ScrollToCursor()
        {
            if (_scroll.panel == null) return;
            if (_lineCursor >= 0 && _lineCursor < _shownLines.Count) _scroll.ScrollToIfChild(_lines[_lineCursor]);
            else _scroll.scrollOffset = Vector2.zero;
        }

        /// <summary>The folder of Player.log on a desktop; null elsewhere (consoles, phones: nothing to open).</summary>
        private static string DefaultLogFolder()
        {
            switch (Application.platform)
            {
                case RuntimePlatform.LinuxPlayer:
                case RuntimePlatform.WindowsPlayer:
                case RuntimePlatform.OSXPlayer:
                case RuntimePlatform.LinuxEditor:
                case RuntimePlatform.WindowsEditor:
                case RuntimePlatform.OSXEditor:
                    string log = Application.consoleLogPath;
                    return string.IsNullOrEmpty(log) ? null : Path.GetDirectoryName(log);
                default:
                    return null;
            }
        }
    }
}
