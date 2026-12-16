#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Esc-menu page for renaming Tidus, party members, and aeons (<c>0..=17</c>).
    /// Hosted above <see cref="PauseView"/>'s backdrop while the game stays paused,
    /// mirroring <see cref="AnywhereLoadView"/>'s menu integration.
    /// </summary>
    internal sealed class CharacterRenameView : VisualElement
    {
        private readonly VisualElement _panel, _listContainer;
        private readonly ScrollView _scroll;
        private readonly Label _subtitle, _notice;
        private readonly Button _filterBtn, _renameBtn;
        /// <summary>Lane B453: the window shell's breadcrumb ("FFX Unity › Rename characters"), Back and Close at the top
        /// right, and the key help as key badges (keyboard, Xbox-style pad, PlayStation pad), built once.</summary>
        private readonly ShellHeader _shell;
        private readonly KeyBadgeRow _keys;
        private readonly KeyHint[][] _hints = new KeyHint[3][];
        /// <summary>Lane B453: Close (×) closes the whole Esc menu (the owner wires it); null: Close leaves the page.</summary>
        internal Action? CloseAll;
        private readonly List<Button> _rowButtons = new();

        private CharRenameCatalog? _catalog;
        private CharacterRenameModel.Listing _listing = new();
        private bool _open, _showAll, _pad, _playStation;
        private int _cursor;
        private string _noticeText = "";

        internal event Action? Closed;
        internal event Action<CharRenameCatalog, CharRenameEntry>? RenameRequested;

        internal bool IsOpen => _open;
        internal int CursorForTest => _cursor;
        internal bool ShowAllForTest => _showAll;
        internal string NoticeForTest => _noticeText;
        internal IReadOnlyList<CharacterRenameModel.Row> RowsForTest => _listing.Rows;

        internal CharacterRenameView()
        {
            name = "char-rename-layer";
            AddToClassList("ui-dimmer");
            AddToClassList("char-rename-dimmer");

            RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            RegisterCallback<PointerUpEvent>(e =>
            {
                if (_open && e.target == this && e.button == 0) { GoBack(); e.StopPropagation(); }
            });

            var area = SafeArea.Create(this, SafeAreaRole.Menu);
            area.style.justifyContent = Justify.Center;
            area.style.alignItems = Align.Center;

            _panel = Ui.Panel(area, "char-rename-panel", 760);
            _panel.AddToClassList("char-rename-panel");
            _panel.pickingMode = PickingMode.Position;

            var header = new VisualElement();
            header.AddToClassList("char-rename-header");
            _panel.Add(header);

            var titleCol = new VisualElement();
            titleCol.AddToClassList("char-rename-title-col");
            header.Add(titleCol);
            // lane B453: the breadcrumb is the page's title; Back and Close stand at the panel's top right
            _shell = new ShellHeader(titleCol, _panel);
            _shell.CrumbRow.AddToClassList("char-rename-title");
            _shell.Buttons.AddToClassList("char-rename-shell-buttons");
            _shell.Crumbs(1, ShellHeader.Home, "Rename characters");
            _shell.CrumbClicked = _ => GoBack();
            _shell.Back = GoBack;
            _shell.Close = CloseClicked;
            _subtitle = Ui.Label(titleCol, "char-rename-subtitle",
                "Rename Tidus, party members, and aeons. Changes save with your game.");

            _filterBtn = new Button(() => ToggleShowAll())
            {
                name = "char-rename-filter",
                text = CharacterRenameModel.FilterButtonLabel(false, 0, CharacterRenameModel.CharacterCount),
                focusable = false,
            };
            _filterBtn.AddToClassList("save-button");
            _filterBtn.AddToClassList("char-rename-filter");
            header.Add(_filterBtn);

            _notice = Ui.Label(_panel, "char-rename-notice", "");
            Ui.Show(_notice, false);

            _scroll = new ScrollView(ScrollViewMode.Vertical) { name = "char-rename-scroll", focusable = false };
            _scroll.AddToClassList("char-rename-scroll");
            FfxuKeys.DisableFocusRecursive(_scroll);
            _panel.Add(_scroll);

            _listContainer = new VisualElement { name = "char-rename-list" };
            _listContainer.AddToClassList("char-rename-list");
            _scroll.Add(_listContainer);

            var footer = new VisualElement();
            footer.AddToClassList("char-rename-footer");
            _panel.Add(footer);

            // lane B453: the key help as key badges (was "[↑↓] Select  ·  [Enter] Rename  ·  …" text)
            _keys = new KeyBadgeRow(footer, "char-rename-help", 4);
            Action back = GoBack, rename = ConfirmSelected, all = () => ToggleShowAll();
            _hints[0] = new[]
            {
                new KeyHint(KeyBadgeRow.Esc, "Back", back), new KeyHint(KeyBadgeRow.UpDown, "Select"),
                new KeyHint(KeyBadgeRow.Enter, "Rename", rename), new KeyHint(KeyBadgeRow.Tab, "Show all / Joined", all),
            };
            for (int d = 1; d < 3; d++)
            {
                bool ps = d == 2;
                _hints[d] = new[]
                {
                    new KeyHint(KeyBadgeRow.PadEast(ps), "Back", back), new KeyHint(KeyBadgeRow.DPad, "Select"),
                    new KeyHint(KeyBadgeRow.PadSouth(ps), "Rename", rename),
                    new KeyHint(KeyBadgeRow.PadNorth(ps), "Show all / Joined", all),
                };
            }
            _keys.Show(_hints[0]);

            var buttons = new VisualElement();
            buttons.AddToClassList("char-rename-buttons");
            footer.Add(buttons);

            _renameBtn = new Button(ConfirmSelected) { name = "char-rename-confirm", text = "Rename", focusable = false };
            _renameBtn.AddToClassList("save-button");
            _renameBtn.AddToClassList("name-entry-confirm");
            buttons.Add(_renameBtn);
            // lane B453: the footer's Back button is gone: the shell's ← (top right) and the Back key badge do it

            Ui.Show(this, false);
        }

        internal void Open(CharRenameCatalog? catalog, bool pad, bool playStation)
        {
            _open = true;
            _pad = pad;
            _playStation = playStation;
            _noticeText = catalog == null ? "Loading character list…" : "";
            _catalog = catalog;
            Rebuild(keepTarget: -1);
            UpdateHelp();
            Ui.Show(this, true);
        }

        internal void UpdateCatalog(CharRenameCatalog catalog, string? notice = null)
        {
            int keepTarget = _cursor >= 0 && _cursor < _listing.Rows.Count ? _listing.Rows[_cursor].Target : -1;
            _catalog = catalog;
            if (notice != null) _noticeText = notice;
            else if (!catalog.save_valid) _noticeText = "Load or start a game before renaming characters.";
            else if (_noticeText == "Loading character list…") _noticeText = "";
            if (_open) Rebuild(keepTarget);
        }

        internal void Hide()
        {
            _open = false;
            Ui.Show(this, false);
        }

        internal void SetPad(bool pad, bool playStation)
        {
            if (_pad == pad && _playStation == playStation) return;
            _pad = pad;
            _playStation = playStation;
            UpdateHelp();
        }

        internal void Navigate(bool up, bool down, bool confirm, bool toggleAll)
        {
            if (!_open) return;
            if (toggleAll)
            {
                ToggleShowAll();
                return;
            }
            int count = _listing.Rows.Count;
            if (count == 0) return;
            if (up || down)
            {
                _cursor = (_cursor + (up ? count - 1 : 1)) % count;
                UpdateSelection();
            }
            if (confirm) ConfirmSelected();
        }

        internal void GoBack()
        {
            if (!_open) return;
            Hide();
            Closed?.Invoke();
        }

        /// <summary>Lane B453: the top right ×: closes the Esc menu where the owner wired it, else leaves the page.</summary>
        private void CloseClicked()
        {
            if (!_open) return;
            if (CloseAll != null) CloseAll();
            else GoBack();
        }

        internal string HelpTextForTest => _keys.Text;
        internal KeyBadgeRow KeysForTest => _keys;
        internal ShellHeader HeaderForTest => _shell;
        /// <summary>Lane B453: the shell's layout checks on this page (the self-check logs them).</summary>
        internal string ShellReport() => ShellChecks.PageReport(_panel, _shell, _keys);

        internal void ToggleShowAllForTest() => ToggleShowAll();

        internal void SelectRowForTest(int index)
        {
            if (!_open || index < 0 || index >= _listing.Rows.Count) return;
            _cursor = index;
            UpdateSelection();
            ConfirmSelected();
        }

        private void ToggleShowAll()
        {
            int keepTarget = _cursor >= 0 && _cursor < _listing.Rows.Count ? _listing.Rows[_cursor].Target : -1;
            _showAll = !_showAll;
            Rebuild(keepTarget);
        }

        private void ConfirmSelected()
        {
            if (!_open || _catalog == null || !_catalog.save_valid || _cursor < 0 || _cursor >= _listing.Rows.Count) return;
            RenameRequested?.Invoke(_catalog, _listing.Rows[_cursor].Entry);
        }

        private void Rebuild(int keepTarget)
        {
            _listContainer.Clear();
            _rowButtons.Clear();
            _listing = CharacterRenameModel.Build(_catalog, _showAll);

            _filterBtn.text = CharacterRenameModel.FilterButtonLabel(_showAll, _listing.Rows.Count, _listing.TotalCount);
            Ui.Text(_notice, _noticeText);
            Ui.Show(_notice, _noticeText.Length > 0);

            if (_catalog == null)
            {
                Ui.Label(_listContainer, "char-rename-empty", "Loading character list…");
                _cursor = 0;
                _renameBtn.SetEnabled(false);
                return;
            }

            if (_listing.PartyCount > 0)
                Ui.Label(_listContainer, "char-rename-section", "Party");

            bool addedAeonHeader = false;
            for (int i = 0; i < _listing.Rows.Count; i++)
            {
                var row = _listing.Rows[i];
                if (row.IsAeon && !addedAeonHeader)
                {
                    addedAeonHeader = true;
                    Ui.Label(_listContainer, "char-rename-section", "Aeons");
                }
                int idx = i;
                var btn = new Button(() =>
                {
                    _cursor = idx;
                    UpdateSelection();
                    ConfirmSelected();
                })
                {
                    name = $"char-rename-row-{row.Target}",
                    focusable = false,
                };
                btn.AddToClassList("ui-row");
                btn.AddToClassList("char-rename-row");
                if (!row.InParty && !row.HasJoined && row.Target != 0)
                    btn.AddToClassList("char-rename-row-unjoined");

                var left = new VisualElement { pickingMode = PickingMode.Ignore };
                left.AddToClassList("char-rename-row-left");
                btn.Add(left);

                var nameLabel = Ui.Label(left, "char-rename-row-name", row.CurrentName);
                nameLabel.pickingMode = PickingMode.Ignore;
                if (row.Subtitle.Length > 0)
                {
                    var sub = Ui.Label(left, "char-rename-row-default", row.Subtitle);
                    sub.pickingMode = PickingMode.Ignore;
                }

                var right = new VisualElement { pickingMode = PickingMode.Ignore };
                right.AddToClassList("char-rename-row-right");
                btn.Add(right);

                var badge = Ui.Label(right, "char-rename-badge", row.Badge);
                badge.pickingMode = PickingMode.Ignore;
                if (row.IsCustom)
                {
                    var customTag = Ui.Label(right, "char-rename-badge-custom", "Renamed");
                    customTag.pickingMode = PickingMode.Ignore;
                }

                _listContainer.Add(btn);
                _rowButtons.Add(btn);
            }

            if (!_showAll && _listing.AeonCount == 0)
            {
                Ui.Label(_listContainer, "char-rename-section", "Aeons");
                Ui.Label(_listContainer, "char-rename-empty",
                    "No aeons unlocked yet. Use \"Show all\" to rename aeons ahead of time.");
            }

            int nextCursor = 0;
            if (keepTarget >= 0)
            {
                for (int i = 0; i < _listing.Rows.Count; i++)
                    if (_listing.Rows[i].Target == keepTarget) { nextCursor = i; break; }
            }
            else if (_cursor >= 0 && _cursor < _listing.Rows.Count)
            {
                nextCursor = _cursor;
            }
            _cursor = _listing.Rows.Count > 0 ? Math.Clamp(nextCursor, 0, _listing.Rows.Count - 1) : 0;
            _renameBtn.SetEnabled(_catalog.save_valid && _listing.Rows.Count > 0);
            UpdateSelection();
        }

        private void UpdateSelection()
        {
            for (int i = 0; i < _rowButtons.Count; i++)
                _rowButtons[i].EnableInClassList("ui-row-selected", i == _cursor);
            if (_cursor >= 0 && _cursor < _rowButtons.Count && _scroll.panel != null)
                _scroll.ScrollToIfChild(_rowButtons[_cursor]);
        }

        private void UpdateHelp()
        {
            _keys.Show(_hints[!_pad ? 0 : _playStation ? 2 : 1]);
        }
    }
}
