// FFXU (lane B422, grant-party-window): the Mods page's output box: what a mod's actions said, whole, in a scrollable box of
// its own under the page's rows (a toast's one row cuts at 120 characters; a seven-member grant's result is longer). The
// lines come from ModActions (ModRuntime.Toast while the menu is open, and the page's own Run): the box only draws them.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// One mod's output on its page (Esc › Mods): a caption with Clear, and a scroll box of the last
    /// <see cref="ModActions.OutputLines"/> lines, the newest last. Shown while that mod's page is open and it has lines;
    /// the one-line note under the page gives way to it. Drawn again only when the lines changed: nothing here runs on a
    /// steady frame.
    /// </summary>
    internal sealed class ModOutputView
    {
        internal readonly VisualElement Root;
        private readonly Button _clear;
        private readonly ScrollView _scroll;
        private readonly List<Label> _lines = new List<Label>(ModActions.OutputLines);
        private readonly List<ModOutputLine> _shown = new List<ModOutputLine>(ModActions.OutputLines);
        private string _modId = "";
        private int _version = -1;
        private bool _wanted, _follow = true;

        internal bool Shown { get; private set; }
        internal int LineCount => _lines.Count;

        internal ModOutputView(VisualElement page)
        {
            Root = new VisualElement { name = "pc-mod-output", pickingMode = PickingMode.Ignore };
            Root.AddToClassList("pc-mod-output");
            var head = new VisualElement { name = "pc-mod-output-head", pickingMode = PickingMode.Ignore };
            head.AddToClassList("pc-mod-output-head");
            Ui.Label(head, "ui-copy", "Output").AddToClassList("pc-mod-output-caption");
            _clear = new Button
            {
                name = "pc-mod-output-clear",
                text = "Clear",
                tooltip = "Forget what this mod said",
                focusable = false,
                usageHints = UsageHints.DynamicColor,
            };
            _clear.AddToClassList("pc-mod-btn");
            _clear.AddToClassList("pc-mod-output-clear");
            _clear.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); ClearForTest(); });
            head.Add(_clear);
            Root.Add(head);
            _scroll = new ScrollView(ScrollViewMode.Vertical) { name = "pc-mod-output-scroll", focusable = false };
            _scroll.AddToClassList("pc-settings-scroll");
            _scroll.AddToClassList("pc-mod-output-scroll");
            _scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _scroll.mouseWheelScrollSize = 28f;
            FfxuKeys.DisableFocusRecursive(_scroll);
            // the newest line stays in view, as long as the player has not scrolled up (ModLogsView's rule)
            _scroll.verticalScroller.valueChanged += v => _follow = v >= _scroll.verticalScroller.highValue - 1f;
            _scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => FollowNewest());
            Root.Add(_scroll);
            Root.style.display = DisplayStyle.None;
        }

        /// <summary>The page shows mod <paramref name="modId"/>: its output box with its lines (kept ones included).</summary>
        internal void Show(string modId)
        {
            if (_modId != modId)
            {
                _modId = modId;
                _version = -1;
                _shown.Clear();
                _follow = true;
            }
            _wanted = true;
            // opened again with the lines it still holds (Back closed the page; nothing ran since): the frame's Tick
            // has nothing new to draw, so the box comes back from here, not from it
            Present(_shown.Count > 0);
        }

        internal void Hide()
        {
            _wanted = false;
            Present(false);
        }

        /// <summary>The page's frame: draws the lines again when they changed (or the first line came while the page is open).</summary>
        internal void Tick()
        {
            if (!_wanted || _modId.Length == 0) return;
            int version = ModActions.OutputVersion;
            if (version == _version) return;
            _version = version;
            var lines = ModActions.OutputOf(_modId);
            bool same = lines.Count == _shown.Count;
            for (int i = 0; same && i < lines.Count; i++)
                same = lines[i].Text == _shown[i].Text && lines[i].Error == _shown[i].Error;
            if (same) return;
            _shown.Clear();
            for (int i = 0; i < lines.Count; i++) _shown.Add(lines[i]);
            var content = _scroll.contentContainer;
            while (_lines.Count < lines.Count)
            {
                // the lines are kept and drawn again, as the log's are: nothing is made while the page is open
                var label = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
                label.AddToClassList("pc-mod-output-line");
                _lines.Add(label);
                content.Add(label);
            }
            while (_lines.Count > lines.Count)
            {
                _lines[_lines.Count - 1].RemoveFromHierarchy();
                _lines.RemoveAt(_lines.Count - 1);
            }
            for (int i = 0; i < lines.Count; i++)
            {
                Ui.Text(_lines[i], lines[i].Text);
                _lines[i].EnableInClassList("pc-mod-output-error", lines[i].Error);
            }
            Present(lines.Count > 0);
            _follow = true;
            FollowNewest();
        }

        private void Present(bool shown)
        {
            Shown = shown;
            Root.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void FollowNewest()
        {
            if (!_follow || !Shown) return;
            var scroller = _scroll.verticalScroller;
            if (scroller.value < scroller.highValue - 0.5f) scroller.value = scroller.highValue;
        }

        internal string LineText(int i) => (uint)i < (uint)_lines.Count ? _lines[i].text : "";

        internal bool LineIsError(int i) => (uint)i < (uint)_lines.Count && _lines[i].ClassListContains("pc-mod-output-error");

        /// <summary>Clear: forgets the mod's lines (the button, and the tests).</summary>
        internal void ClearForTest()
        {
            if (_modId.Length > 0) ModActions.ClearOutput(_modId);
        }
    }
}
