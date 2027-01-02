#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using FFXU.Runtime.Saves;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    // Shared save-screen presentation. The host owns the game's open/close handshake.
    //
    // Four uses: the game's Load screen (the title's Load), its Save screen (a save sphere), the Esc menu's
    // Saves page (OpenMenu: "menu mode"), and the game-stopped recovery Saves screen. In menu mode the page has an
    // action bar above the list (Quick save, Load the latest quick save, when the game was last saved) and per-save
    // actions below it (Load, Keep as a save, Rename, Note, Pin, Delete; lane B473 added Note), and every key and pad
    // press comes from the owner through Navigate: nothing on the page takes UI Toolkit's focus, so one press never
    // acts twice.
    internal sealed class AnywhereLoadView : VisualElement
    {
        private const int PageSize = 24, RowHeight = 80;
        private const double DoubleClickSeconds = 0.45;
        private const double ScrollSuppressSeconds = 0.25;
        private const float DoubleClickRadius = 10f;
        private const float PopupMargin = 8f;
        /// <summary>The save picture: at most this tall in a roomy pane, and its floor, which is also its height when it
        /// sits beside the head of a save (lane B420).</summary>
        private const float DetailsPictureHeight = 200f, DetailsPictureMinHeight = 84f;
        /// <summary>A details pane shorter than this (the body's height) is compact: tighter party rows and the picture
        /// beside the head. A party of seven under a full picture needs 377 px (lane B420).</summary>
        private const float DetailsCompactBelow = 385f;

        private readonly Label _title;
        /// <summary>Lane B453: the window shell's breadcrumb, Back and Close (menu mode), and the key badges.</summary>
        private readonly ShellHeader _shell;
        private readonly KeyBadgeRow _keys;
        private readonly KeyHint[][][] _hintSets;
        /// <summary>Lane B453: Close (×, the pad's Start) on the Esc menu's Saves page closes the whole menu, as on its
        /// other pages; true when it did. Null or false: × leaves the page (the title's Load, a save sphere, the
        /// game-stopped screen).</summary>
        internal Func<bool>? CloseAll;
        private readonly VisualElement _panel, _body;
        private readonly ScrollView _detailsScroll;
        private readonly VisualElement _pictureFrame;
        private readonly Image _picture = new() { scaleMode = ScaleMode.ScaleToFit };
        private readonly VisualElement _detailContent, _detailMeta, _detailEmpty, _detailDamaged;
        private readonly Label _detailPlace, _detailSub, _detailMemo, _detailNote, _metaPlayValue, _metaGilValue;
        private readonly Label _emptyTitle, _emptySub, _damagedTitle, _damagedSub, _damagedBody;
        private readonly VisualElement _partyTable, _partyRowsHost, _partyDivider;
        private readonly Label _partyHeadMp, _partyError;
        private readonly List<PartyRow> _partyRows = new();
        private readonly List<string> _partyNames = new();

        private Func<int, string>? _placeName;
        private Func<SavedPartyMember, string>? _decode;
        private SaveEntry? _shown;
        private readonly ListView _list = new() { fixedItemHeight = RowHeight, virtualizationMethod = CollectionVirtualizationMethod.FixedHeight };
        private readonly ScrollView? _listScroll;
        private readonly Label _status = new();
        private readonly Button _classic, _anywhere, _primary, _copy, _keep, _delete, _close;

        // Popup confirmation overlay (lane B390): drawn over the page so nothing shifts or changes size.
        private readonly VisualElement _confirmScrim, _confirmCard, _confirmButtons;
        private readonly Label _confirmHeading, _confirmNote;
        private readonly Button _cancel, _accept;
        private string _fullPrompt = "";
        private Vector2? _popupPointer;
        private bool _guardOpeningRelease;
        private Vector2? _mouseButtonPointer;
        private int _popupLayoutPasses;
        private int _mouseButtonFrame = -1;
        private int _lastRowClickIndex = -1;
        private double _lastRowClickTime = -10;
        private Vector2 _lastRowClickPos;
        private float _lastRowClickScrollY;
        private double _lastListScrollTime = -10;
        private double _lastNonRowClickTime = -10;
        private bool _programmaticScroll;
        private double _suppressItemsChosenUntil = -10;

        private readonly Dictionary<int, SaveEntry> _entries = new();
        private readonly HashSet<int> _pages = new(), _loadedPages = new();
        private readonly List<int> _slots = new();
        private readonly List<SaveEntry> _quick = new();
        /// <summary>The list's rows after the "New save" row, newest first (lane B187, <see cref="SaveRules.NewestFirst"/>):
        /// <c>~q</c> for <see cref="_quick"/>[q], <c>i</c> for <see cref="_slots"/>[i].</summary>
        private readonly List<int> _order = new();
        private SaveLibrary? _library;
        private Func<SaveEntry, Texture2D?>? _thumbnail;
        private bool _book, _saving, _busy, _active, _externalBusy, _japanese;
        private int _generation;
        private Action? _confirm;
        internal event Action<SaveEntry>? Load;
        internal event Action<SaveEntry?>? Save;
        internal event Action? Closed;
        /// <summary>Slots found empty or short when the list was read: restored from their backups, or damaged.</summary>
        internal event Action<IReadOnlyList<SaveRepair>>? Repaired;
        internal bool Confirming => _confirm != null;

        // ---- Menu mode (the Esc menu's Saves page) ----
        private enum Zone { List, Bar, Actions }
        private readonly VisualElement _menuBar, _actionBar;
        private readonly Button _quickSave, _loadLatest, _keepAs, _rename, _note;
        private readonly Label _lastSaved;
        private readonly TextField _name = new() { maxLength = SaveLibrary.MaxLabel, isDelayed = false };
        private readonly List<(Button Button, Action Press)> _barItems = new(), _actionItems = new();
        private bool _menu, _anywhereOn = true, _confirmAccept, _renaming;
        /// <summary>The open text box is a note's (else a rename's): the key badges say which.</summary>
        private bool _typingNote;
        /// <summary>The last file write a button started; tests wait for it.</summary>
        private Task? _writing;
        private string _loadReason = "", _saveReason = "", _afterReload = "";
        private Zone _zone;
        private int _zoneIndex;
        private SaveEntry? _latest;
        /// <summary>The page's Quick save button (menu mode).</summary>
        internal event Action? QuickSave;
        /// <summary>The load confirmation's text for a save (menu mode: it says whether the progress is kept).</summary>
        internal Func<SaveEntry, string>? LoadPrompt;
        internal bool MenuMode => _menu;
        /// <summary>The page's panel on screen (the Saves page's own toast is placed in its title row).</summary>
        internal Rect PanelBounds => _panel.worldBound;
        /// <summary>The text box is open (a rename's name, or a save's note): letters belong to it, not to the page's
        /// controls.</summary>
        internal bool Renaming => _renaming;
        /// <summary>Self-checks: names of party members currently shown in the details table.</summary>
        internal IReadOnlyList<string> PartyNamesForTest => _partyNames;
        /// <summary>Self-checks: how many of the rows shown are the front line (0 with no table).</summary>
        internal int PartyFrontLineForTest { get; private set; }
        /// <summary>Tests: how many times the details panel started reading a save's party.</summary>
        internal int PartyReadCountForTest { get; private set; }
        internal string ConfirmHeading => _confirmHeading.text;
        internal string ConfirmNote => _confirmNote.text;
        /// <summary>Self-checks: the details pane's note on where the save loads, and whether it is shown.</summary>
        internal string DetailNoteForTest => _detailNote.text;
        internal bool DetailNoteShown => _detailNote.style.display != DisplayStyle.None;

        internal AnywhereLoadView()
        {
            name = "saves-layer";
            AddToClassList("ui-dimmer");
            var area = SafeArea.Create(this, SafeAreaRole.Menu); // lane B11 / B84
            area.style.justifyContent = Justify.Center;
            area.style.alignItems = Align.Center;
            _panel = Ui.Panel(area, "save-screen", 990);
            _panel.style.position = Position.Relative;
            _panel.style.maxHeight = Length.Percent(95);

            // Title + top-right [X] close button (leaves the page directly; never dual-use for cancelling a confirm).
            // Lane B453: the window shell's header: in menu mode the breadcrumb ("FFX|U › Saves") stands where the
            // title is, and Back (←) sits beside Close (×) at the top right, as on every Esc menu page.
            var head = new VisualElement { name = "save-head", pickingMode = PickingMode.Ignore };
            head.AddToClassList("save-head");
            _panel.Add(head);
            _title = Ui.Label(head, "ui-title");
            _title.AddToClassList("save-title");
            _shell = new ShellHeader(head, _panel, "save-close");
            _shell.CrumbRow.AddToClassList("save-crumbs");
            _shell.Buttons.AddToClassList("save-shell-buttons");
            _shell.CrumbClicked = _ => ClosePage();
            _shell.Back = GoBack;
            _shell.Close = CloseClicked;
            _close = _shell.CloseButton;

            _menuBar = Bar(); _menuBar.AddToClassList("save-menu-bar"); _panel.Add(_menuBar);
            Action quickSave = () => { if (Idle) QuickSave?.Invoke(); };
            Action loadLatest = () => { if (Idle && _latest != null) TryLoad(_latest); };
            _quickSave = ActionButton(_menuBar, "Quick save", quickSave);
            _loadLatest = ActionButton(_menuBar, "Load the latest quick save", loadLatest);
            _barItems.Add((_quickSave, quickSave));
            _barItems.Add((_loadLatest, loadLatest));
            _lastSaved = Ui.Label(_menuBar, "save-last");

            var books = Bar(); books.AddToClassList("save-tabs"); _panel.Add(books);
            _anywhere = ActionButton(books, "Anywhere", () => { if (_book) SwitchBook(false); });
            _classic = ActionButton(books, "Classic", () => { if (!_book) SwitchBook(true); });
            _classic.AddToClassList("save-tab"); _anywhere.AddToClassList("save-tab");

            _body = new VisualElement(); _body.AddToClassList("save-body"); _panel.Add(_body);
            _body.Add(_list); _list.AddToClassList("save-list");

            _detailsScroll = new ScrollView();
            _detailsScroll.AddToClassList("save-details");
            _detailsScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _detailsScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _body.Add(_detailsScroll);
            FfxuKeys.DisableFocusRecursive(_detailsScroll);
            // Its content is as tall as the pane when it fits (Unity leaves it as short as its content), so the picture
            // can take the height the details under it leave (lane B420).
            _detailsScroll.contentContainer.style.flexGrow = 1f;

            // A save's details (lane B420): the picture and the head side by side in one intro block (stacked in a roomy
            // pane, the picture beside the head in a compact one), then the party table.
            _detailContent = new VisualElement { name = "save-detail-content" };
            _detailContent.AddToClassList("save-detail-content");
            _detailsScroll.Add(_detailContent);
            var detailIntro = new VisualElement { name = "save-detail-intro" };
            detailIntro.AddToClassList("save-detail-intro");
            _detailContent.Add(detailIntro);
            var detailText = new VisualElement { name = "save-detail-text" };
            detailText.AddToClassList("save-detail-text");

            // Picture frame (keeps aspect ratio; fills available width cleanly, larger for Anywhere & Classic saves).
            // It comes first in the intro block: above the head in a column, beside it from the right in a compact row.
            _pictureFrame = new VisualElement { name = "save-picture-frame" };
            _pictureFrame.AddToClassList("save-picture-frame");
            _picture.AddToClassList("save-picture");
            _pictureFrame.Add(_picture);
            _pictureFrame.style.display = DisplayStyle.None;
            detailIntro.Add(_pictureFrame);
            detailIntro.Add(detailText);

            // Header block, Play time / Gil pairs, party table.
            var detailHead = new VisualElement(); detailHead.AddToClassList("save-detail-head");
            detailText.Add(detailHead);
            _detailPlace = Ui.Label(detailHead, "save-detail-place");
            _detailSub = Ui.Label(detailHead, "save-detail-sub");
            // lane B473: the player's note, under the name and kind, when the save has one
            _detailMemo = Ui.Label(detailHead, "save-detail-note");
            _detailMemo.AddToClassList("save-detail-memo");
            _detailMemo.style.display = DisplayStyle.None;
            _detailNote = Ui.Label(detailHead, "save-detail-note");
            _detailNote.style.display = DisplayStyle.None;

            _detailMeta = new VisualElement(); _detailMeta.AddToClassList("save-meta-row");
            detailText.Add(_detailMeta);
            _metaPlayValue = AddMetaPair(_detailMeta, "Play time", "save-meta-val");
            _metaGilValue = AddMetaPair(_detailMeta, "Gil", "save-meta-gil");

            _partyTable = new VisualElement { name = "save-party-table" };
            _partyTable.AddToClassList("save-party-table");
            _detailContent.Add(_partyTable);
            var partyHead = new VisualElement(); partyHead.AddToClassList("save-party-row"); partyHead.AddToClassList("save-party-head");
            _partyTable.Add(partyHead);
            Ui.Label(partyHead, "save-party-name", "Name");
            Ui.Label(partyHead, "save-party-slv", "S.Lv");
            Ui.Label(partyHead, "save-party-hp", "HP");
            _partyHeadMp = Ui.Label(partyHead, "save-party-mp", "MP");
            _partyRowsHost = new VisualElement();
            _partyTable.Add(_partyRowsHost);
            // Lane B420: a thin rule under the front line's rows, above the reserve's. Not a row itself.
            _partyDivider = new VisualElement { name = "save-party-divider", pickingMode = PickingMode.Ignore };
            _partyDivider.AddToClassList("save-party-divider");
            _partyDivider.style.display = DisplayStyle.None;
            _partyTable.style.display = DisplayStyle.None;

            _partyError = Ui.Label(_detailContent, "save-party-error");
            _partyError.style.display = DisplayStyle.None;

            // Empty / "New save" details state.
            _detailEmpty = new VisualElement { name = "save-detail-empty" };
            _detailEmpty.AddToClassList("save-detail-card");
            _emptyTitle = Ui.Label(_detailEmpty, "save-detail-place");
            _emptySub = Ui.Label(_detailEmpty, "save-detail-sub");
            _detailEmpty.style.display = DisplayStyle.None;
            _detailsScroll.Add(_detailEmpty);

            // Damaged save details state.
            _detailDamaged = new VisualElement { name = "save-detail-damaged" };
            _detailDamaged.AddToClassList("save-detail-card");
            _detailDamaged.AddToClassList("save-detail-damaged");
            _damagedTitle = Ui.Label(_detailDamaged, "save-detail-place");
            _damagedSub = Ui.Label(_detailDamaged, "save-detail-sub");
            _damagedBody = Ui.Label(_detailDamaged, "save-damaged-body");
            _detailDamaged.style.display = DisplayStyle.None;
            _detailsScroll.Add(_detailDamaged);

            _panel.RegisterCallback<GeometryChangedEvent>(e =>
                _body.EnableInClassList("save-body-narrow", e.newRect.width < 600));
            _body.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (Mathf.Abs(e.newRect.width - e.oldRect.width) > 2f || Mathf.Abs(e.newRect.height - e.oldRect.height) > 2f)
                    UpdatePictureSize();
            });
            _detailsScroll.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (Mathf.Abs(e.newRect.width - e.oldRect.width) > 2f || Mathf.Abs(e.newRect.height - e.oldRect.height) > 2f)
                    UpdatePictureSize();
            });

            _list.style.flexShrink = 1;
            _list.focusable = true;
            _list.style.minHeight = 0;
            _list.makeItem = MakeRow;
            _list.bindItem = BindRow;
            _list.unbindItem = (element, _) => ((Row)element).Unbind();
            _list.destroyItem = element => ((Row)element).ClearPicture();
            _list.selectionChanged += _ =>
            {
                _list.Query<Row>().ForEach(row => row.SetSelected(_list.selectedIndex));
                if (_menu && _zone == Zone.Actions) SetZone(Zone.List, 0);
                UpdateActions();
            };
            _list.itemsChosen += _ =>
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now < _suppressItemsChosenUntil || now - _lastListScrollTime < ScrollSuppressSeconds) return;
                Submit();
            };
            _listScroll = _list.Q<ScrollView>();
            _list.RegisterCallback<WheelEvent>(_ => MarkListScrolled(), TrickleDown.TrickleDown);
            if (_listScroll != null) _listScroll.verticalScroller.valueChanged += _ => { if (!_programmaticScroll) MarkListScrolled(); };

            var actions = _actionBar = Bar(); _actionBar.AddToClassList("save-action-bar"); _panel.Add(actions);
            Action load = () => { if (_menu) TryLoad(Entry(_list.selectedIndex)); else Submit(); };
            Action pin = () => ChangeManaged(false), delete = () => ChangeManaged(true);
            _primary = ActionButton(actions, "Load", load);
            _primary.AddToClassList("save-button-primary");
            _copy = ActionButton(actions, "Copy autosave to a new slot", Copy);
            _keepAs = ActionButton(actions, "Keep as a save", KeepSelected);
            _rename = ActionButton(actions, "Rename", RenameSelected);
            _note = ActionButton(actions, "Note", NoteSelected);
            _keep = ActionButton(actions, "Pin", pin);
            _delete = ActionButton(actions, "Delete", delete);
            _delete.AddToClassList("save-button-danger");
            // in the order they are drawn, which is the order Left and Right walk: Note sits between Rename and Pin
            _actionItems.Add((_primary, load));
            _actionItems.Add((_keepAs, KeepSelected));
            _actionItems.Add((_rename, RenameSelected));
            _actionItems.Add((_note, NoteSelected));
            _actionItems.Add((_keep, pin));
            _actionItems.Add((_delete, delete));

            // One line is always kept for the status, so the list does not jump as messages come and go.
            _panel.Add(_status); _status.AddToClassList("save-status");
            // lane B453: the key help as key badges (was a "[↑↓] Select a save    [X / Esc] Back" text line)
            _keys = new KeyBadgeRow(_panel, "save-keys", 5);
            _hintSets = BuildHints();
            _keys.Show(_hintSets[0][0]);

            // ---- Popup confirmation overlay (lane B390) ----
            _confirmScrim = new VisualElement { name = "save-confirm-scrim", pickingMode = PickingMode.Position };
            _confirmScrim.AddToClassList("save-confirm-scrim");
            _confirmScrim.style.display = DisplayStyle.None;
            _confirmScrim.RegisterCallback<WheelEvent>(e => e.StopPropagation());
            _confirmScrim.RegisterCallback<PointerDownEvent>(e =>
            {
                _guardOpeningRelease = false;
                _lastRowClickIndex = -1;
                _lastNonRowClickTime = Time.realtimeSinceStartupAsDouble;
                if (e.target == _confirmScrim && e.button == 0)
                {
                    if (_close.enabledSelf && _close.worldBound.Contains(e.position)) CloseClicked();
                    else Cancel();
                    e.StopPropagation();
                }
            });
            Add(_confirmScrim);

            _confirmCard = new VisualElement { name = "save-confirm-card", pickingMode = PickingMode.Position };
            _confirmCard.AddToClassList("ui-panel");
            _confirmCard.AddToClassList("save-confirm-card");
            _confirmScrim.Add(_confirmCard);

            _confirmHeading = Ui.Label(_confirmCard, "save-confirm-heading");
            _confirmHeading.name = "save-confirm-heading";
            _confirmNote = Ui.Label(_confirmCard, "save-confirm-note");
            _confirmNote.name = "save-confirm-note";
            _confirmNote.style.display = DisplayStyle.None;

            _name.AddToClassList("save-name");
            _confirmCard.Add(_name);
            _name.style.display = DisplayStyle.None;
            FfxuKeys.SetInputFocusable(_name, false);

            _confirmButtons = new VisualElement { name = "save-confirm-buttons" };
            _confirmButtons.AddToClassList("save-confirm-buttons");
            _confirmCard.Add(_confirmButtons);
            _cancel = ActionButton(_confirmButtons, "Cancel", Cancel);
            _cancel.name = "save-confirm-cancel";
            _cancel.AddToClassList("save-confirm-btn");
            _cancel.RegisterCallback<PointerDownEvent>(_ => { _guardOpeningRelease = false; _lastRowClickIndex = -1; _lastNonRowClickTime = Time.realtimeSinceStartupAsDouble; }, TrickleDown.TrickleDown);
            _accept = ActionButton(_confirmButtons, "Confirm", Accept);
            _accept.name = "save-confirm-accept";
            _accept.AddToClassList("save-confirm-btn");
            _accept.RegisterCallback<PointerDownEvent>(_ => { _guardOpeningRelease = false; _lastRowClickIndex = -1; _lastNonRowClickTime = Time.realtimeSinceStartupAsDouble; }, TrickleDown.TrickleDown);

            _confirmCard.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (Mathf.Abs(e.newRect.width - e.oldRect.width) > 0.5f
                    || Mathf.Abs(e.newRect.height - e.oldRect.height) > 0.5f
                    || _confirmCard.style.opacity.keyword == StyleKeyword.Null
                    || _confirmCard.style.opacity.value < 0.99f)
                    LayoutPopup();
            });
            _confirmHeading.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (Mathf.Abs(e.newRect.width - e.oldRect.width) > 0.5f || Mathf.Abs(e.newRect.height - e.oldRect.height) > 0.5f)
                    LayoutPopup();
            });
            _confirmButtons.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (Mathf.Abs(e.newRect.width - e.oldRect.width) > 0.5f || Mathf.Abs(e.newRect.height - e.oldRect.height) > 0.5f)
                    LayoutPopup();
            });
            _confirmScrim.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (Mathf.Abs(e.newRect.width - e.oldRect.width) > 2f || Mathf.Abs(e.newRect.height - e.oldRect.height) > 2f)
                {
                    _popupLayoutPasses = 0;
                    LayoutPopup();
                }
            });

            // Track pointer presses/releases so action-bar mouse clicks position the popup under the cursor
            // and the release of a row double-click that opened the popup never triggers a popup button.
            RegisterCallback<PointerUpEvent>(e =>
            {
                if (_guardOpeningRelease && e.button == 0)
                {
                    _guardOpeningRelease = false;
                    e.StopImmediatePropagation();
                    return;
                }
                if (e.button == 0 && !Confirming && IsActionBarTarget(e.target as VisualElement))
                {
                    _mouseButtonPointer = e.position;
                    _mouseButtonFrame = Time.frameCount;
                }
            }, TrickleDown.TrickleDown);

            // The owner consumes Back independently of UI Toolkit focus.
            RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation());
            // Moves come from Navigate (the game's controls, read by the owner), so UI Toolkit's own arrow, stick
            // and Tab navigation must not move the list a second step or double-toggle the confirm popup.
            RegisterCallback<NavigationMoveEvent>(e =>
            {
                if (e.direction is NavigationMoveEvent.Direction.Up or NavigationMoveEvent.Direction.Down
                    or NavigationMoveEvent.Direction.Left or NavigationMoveEvent.Direction.Right)
                    e.StopPropagation();
                else if (Confirming && !_renaming && e.direction is NavigationMoveEvent.Direction.Next or NavigationMoveEvent.Direction.Previous)
                    e.StopPropagation();
            }, TrickleDown.TrickleDown);
            RegisterCallback<KeyDownEvent>(e =>
            {
                if (Confirming && !_renaming && e.keyCode == KeyCode.Tab)
                    e.StopPropagation();
            }, TrickleDown.TrickleDown);
            // In menu mode the owner's Confirm is the only submit (the rename box takes Enter through the owner too).
            RegisterCallback<NavigationSubmitEvent>(e => { if (_menu) e.StopPropagation(); }, TrickleDown.TrickleDown);
            _list.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode is KeyCode.UpArrow or KeyCode.DownArrow or KeyCode.LeftArrow or KeyCode.RightArrow)
                    e.StopPropagation();
            }, TrickleDown.TrickleDown);
            FfxuKeys.DisableFocusRecursive(_list); // keeps the list's focus delegate: Enter and South still choose a row
            foreach (var button in this.Query<Button>().ToList()) button.focusable = false;
            style.display = DisplayStyle.None;
        }

        private bool IsActionBarTarget(VisualElement? target)
        {
            for (var v = target; v != null; v = v.parent)
                if (v == _actionBar || v == _menuBar) return true;
            return false;
        }

        private static Label AddMetaPair(VisualElement parent, string label, string valueClass)
        {
            var pair = new VisualElement();
            pair.AddToClassList("save-meta-pair");
            Ui.Label(pair, "save-meta-label", label);
            var val = Ui.Label(pair, valueClass, "—");
            parent.Add(pair);
            return val;
        }

        private void UpdatePictureSize()
        {
            float paneHeight = _detailsScroll.layout.height > 10f ? _detailsScroll.layout.height : _body.layout.height;
            bool compact = paneHeight > 10f && paneHeight < DetailsCompactBelow;
            _detailsScroll.EnableInClassList("save-details-compact", compact);
            float availW = _detailsScroll.layout.width - 24f;
            if (availW <= 10f) availW = 400f;
            float aspect = _picture.image is { width: > 0, height: > 0 } img
                ? (float)img.width / img.height
                : 16f / 9f;
            // The frame takes the height the details under it leave (its USS flex rule), up to this cap (the width a
            // picture of this shape can have); its width follows from the aspect ratio. So a table of seven is whole
            // in the pane (lane B420). In a compact pane the picture sits beside the head, up to 84 px tall and capped
            // at 36% of the pane's width so wide (21:9) thumbnails never crush the head and Play time / Gil row.
            float compactW = Mathf.Min(DetailsPictureMinHeight * aspect, Mathf.Max(80f, availW * 0.36f));
            float compactH = Mathf.Min(DetailsPictureMinHeight, compactW / aspect);
            var maxHeight = new StyleLength(compact ? compactH : Mathf.Min(DetailsPictureHeight, availW / aspect));
            if (_pictureFrame.style.maxHeight != maxHeight) _pictureFrame.style.maxHeight = maxHeight;
            var height = compact ? new StyleLength(compactH) : new StyleLength(StyleKeyword.Null);
            if (_pictureFrame.style.height != height) _pictureFrame.style.height = height;
            var ratio = new StyleRatio(aspect);
            if (_pictureFrame.style.aspectRatio != ratio) _pictureFrame.style.aspectRatio = ratio;
            var width = compact ? new StyleLength(compactW) : new StyleLength(StyleKeyword.Auto);
            if (_pictureFrame.style.width != width) _pictureFrame.style.width = width;
        }

        private static VisualElement Bar() => new() { style = { flexDirection = FlexDirection.Row, flexWrap = Wrap.Wrap } };
        private static Button ActionButton(VisualElement parent, string text, Action action)
        {
            var button = new Button(action) { text = text };
            button.AddToClassList("ui-row");
            button.AddToClassList("save-button");
            parent.Add(button);
            return button;
        }

        internal void Open(SaveLibrary library, bool classic, bool saving, Func<int, string>? placeName = null,
            Func<SavedPartyMember, string>? decode = null, bool japanese = false)
        {
            _library = library;
            _thumbnail = null; _placeName = placeName; _decode = decode; _japanese = japanese;
            _saving = saving;
            _menu = false;
            Reveal();
            SwitchBook(classic);
        }

        /// <summary>The Esc menu's Saves page: the save list with its action bar and per-save actions.</summary>
        internal void OpenMenu(SaveLibrary library, bool classic, Func<int, string>? placeName = null,
            Func<SavedPartyMember, string>? decode = null, bool japanese = false)
        {
            _library = library;
            _thumbnail = null; _placeName = placeName; _decode = decode; _japanese = japanese;
            _saving = false;
            _menu = true;
            _zone = Zone.List; _zoneIndex = 0;
            Reveal();
            SwitchBook(classic);
        }

        // Synthetic fixtures use the same recycled rows without filesystem IO. With <paramref name="saving"/> the page
        // is laid out as the save sphere's Save screen on its own (lane B420's fit test covers it beside the others).
        // A test gives <paramref name="library"/> too, so the page's file actions (a note) run against its folder.
        internal void Present(IReadOnlyList<SaveEntry> rows, Func<SaveEntry, Texture2D?>? thumbnail = null, bool menu = false,
            bool saving = false, SaveLibrary? library = null)
        {
            _library = library;
            _thumbnail = thumbnail;
            _saving = saving;
            _book = false;
            _menu = menu;
            _zone = Zone.List; _zoneIndex = 0;
            ResetRows();
            Reveal();
            UpdateTabs();
            _quick.AddRange(rows);
            for (int q = 0; q < _quick.Count; q++) _order.Add(~q); // a fixture keeps the order it is given
            _latest = _quick.Find(entry => !entry.Stock);
            RefreshIndex();
        }

        private void Reveal()
        {
            _active = true;
            style.display = DisplayStyle.Flex;
            // The Esc menu's dim and blurred backdrop are already up behind the Saves page.
            style.backgroundColor = _menu ? new StyleColor(Color.clear) : new StyleColor(StyleKeyword.Null);
            _title.text = _menu ? "Saves" : _saving ? "Save game" : "Load a save";
            _primary.text = _saving ? "Save" : "Load";
            Show(_menuBar, _menu); Show(_keys.Root, _menu);
            // lane B453: menu mode shows the breadcrumb and Back in the title's place; the game's own screens keep it
            Show(_title, !_menu); Show(_shell.CrumbRow, _menu); _shell.ShowBack(_menu);
            _shell.Crumbs(1, "Saves");
            Show(_copy, !_saving && !_menu);
            Show(_keepAs, _menu); Show(_rename, _menu); Show(_note, _menu);
            Show(_keep, !_saving); Show(_delete, !_saving);
            SyncFocusable();
            _status.text = "";
        }

        private void SyncFocusable()
        {
            bool allowFocus = !_menu;
            _list.focusable = allowFocus && !Confirming;
            foreach (var button in this.Query<Button>().ToList())
            {
                if (button == _close) button.focusable = false;
                else if (button == _cancel || button == _accept) button.focusable = allowFocus && Confirming && !_renaming;
                else button.focusable = allowFocus && !Confirming;
            }
        }

        private static void Show(VisualElement element, bool show)
        {
            var display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (element.style.display.value != display) element.style.display = display;
        }
        private static void Text(Button button, string text) { if (button.text != text) button.text = text; }

        /// <summary>Menu mode, every frame: why loading or saving is off here (empty: allowed), whether Anywhere saves
        /// are on (off hides Quick save and Keep as a save), and the "Last saved" line.</summary>
        internal void SetPlace(string loadReason, string saveReason, bool anywhereOn, string lastSaved)
        {
            if (_lastSaved.text != lastSaved) _lastSaved.text = lastSaved;
            if (loadReason == _loadReason && saveReason == _saveReason && anywhereOn == _anywhereOn) return;
            _loadReason = loadReason; _saveReason = saveReason; _anywhereOn = anywhereOn;
            UpdateActions();
        }

        private bool Idle => _active && !_externalBusy && !_busy && !Confirming;

        private async void SwitchBook(bool classic, int? select = null, string? selectQuick = null)
        {
            if (!_active || _externalBusy || _busy || Confirming || _library is not { } library) return;
            ResetRows();
            _book = classic;
            UpdateTabs();
            _status.text = "Finding saves…";
            int generation = _generation;
            bool menu = _menu, saving = _saving;
            try
            {
                // an empty or short slot gets its last good copy back before the list is made
                var data = await Task.Run(() => (Repairs: library.Repair(), Slots: library.IndexSlotsNewestFirstTimed(classic),
                    Quick: (menu || !classic) && !saving ? library.ReadManagedEntries() : null));
                if (data.Repairs.Count > 0) Repaired?.Invoke(data.Repairs);
                if (generation != _generation) return;
                foreach (var (slot, _) in data.Slots) _slots.Add(slot);
                if (data.Quick != null && !classic) _quick.AddRange(data.Quick);
                // one order for the whole book: quick saves and numbered saves mixed by when they were written
                _order.AddRange(SaveRules.NewestFirst(_quick, data.Slots));
                _latest = data.Quick is { Count: > 0 } ? data.Quick[0] : null;
                _status.text = _slots.Count + _quick.Count == 0 && !_saving ? "No saves in this book." : "";
                if (data.Repairs.Exists(repair => repair.Restored))
                    _status.text = SaveRepair.Describe(data.Repairs.FindAll(repair => repair.Restored));
                if (_afterReload.Length != 0) { _status.text = _afterReload; _afterReload = ""; }
                RefreshIndex(select, selectQuick);
            }
            catch (Exception e) { if (generation == _generation) _status.text = e.Message; }
        }

        /// <summary>Menu mode: shows the Anywhere book with one quick save highlighted (the one just made).</summary>
        internal void ShowQuick(string id, string status)
        {
            if (!Idle) return;
            _afterReload = status;
            SwitchBook(false, null, id);
        }

        /// <summary>Lane B453: the key badges per device (keyboard, Xbox-style pad, PlayStation pad) and state (the list,
        /// the bar or a save's actions, a confirmation, the rename box; the list again with the pad's Close; then the
        /// note box, lane B473), built once with their clicks.</summary>
        private KeyHint[][][] BuildHints()
        {
            var sets = new KeyHint[3][][];
            Action back = GoBack, cancel = Cancel, accept = Accept, close = CloseClicked;
            Action choose = () => Navigate(false, false, false, false, true);
            sets[0] = new[]
            {
                new[] { new KeyHint(KeyBadgeRow.Esc, "Back", back), new KeyHint(KeyBadgeRow.UpDown, "Select a save"),
                    new KeyHint(KeyBadgeRow.LeftRight, "Book"), new KeyHint("C / " + KeyBadgeRow.Enter, "Actions", choose) },
                new[] { new KeyHint(KeyBadgeRow.Esc, "Back", back), new KeyHint(KeyBadgeRow.LeftRight, "Select"),
                    new KeyHint("C / " + KeyBadgeRow.Enter, "Choose", choose), new KeyHint(KeyBadgeRow.UpDown, "Back to the list") },
                new[] { new KeyHint(KeyBadgeRow.Esc, "Cancel", cancel), new KeyHint(KeyBadgeRow.LeftRight + " / " + KeyBadgeRow.Tab, "Select"),
                    new KeyHint("C / " + KeyBadgeRow.Enter, "Choose", choose) },
                new[] { new KeyHint(KeyBadgeRow.Esc, "Cancel", cancel), new KeyHint(KeyBadgeRow.Enter, "Rename", accept) },
                null!,
                new[] { new KeyHint(KeyBadgeRow.Esc, "Cancel", cancel), new KeyHint(KeyBadgeRow.Enter, "Save note", accept) },
            };
            sets[0][4] = sets[0][0];
            for (int d = 1; d < 3; d++)
            {
                bool ps = d == 2;
                string south = KeyBadgeRow.PadSouth(ps), east = KeyBadgeRow.PadEast(ps);
                var list = new[] { new KeyHint(east, "Back", back), new KeyHint(KeyBadgeRow.DPad, "Select a save or book"),
                    new KeyHint(south, "Actions", choose) };
                sets[d] = new[]
                {
                    list,
                    new[] { new KeyHint(east, "Back to the list", back), new KeyHint(KeyBadgeRow.DPad, "Select"),
                        new KeyHint(south, "Choose", choose) },
                    new[] { new KeyHint(east, "Cancel", cancel), new KeyHint(KeyBadgeRow.DPad, "Select"),
                        new KeyHint(south, "Choose", choose) },
                    new[] { new KeyHint(east, "Cancel", cancel), new KeyHint(south, "Rename", accept) },
                    new[] { list[0], list[1], list[2], new KeyHint(KeyBadgeRow.PadStart(ps), "Close", close) },
                    new[] { new KeyHint(east, "Cancel", cancel), new KeyHint(south, "Save note", accept) },
                };
            }
            return sets;
        }
        private bool _pad, _playStation;
        /// <summary>Menu mode: whether the last press came from a pad, and which (the key badges name its buttons).</summary>
        internal void SetPad(bool pad, bool playStation = false)
        {
            if (_pad == pad && _playStation == playStation) return;
            _pad = pad; _playStation = playStation;
            Highlight();
        }
        /// <summary>Lane B453: the key help as shown, as text ("[Esc] Back    [↑↓] Select a save"), for the checks.</summary>
        internal string HelpTextForTest => _keys.Text;
        internal KeyBadgeRow KeysForTest => _keys;
        internal ShellHeader HeaderForTest => _shell;
        /// <summary>Lane B453: the shell's layout checks on this page (the self-check logs them).</summary>
        internal string ShellReport() => ShellChecks.PageReport(_panel, _shell, _keys);

        /// <summary>Rows before the saves: the save screen's "New save".</summary>
        private int Head => _saving ? 1 : 0;
        /// <summary>The list row of a numbered save (its index in <see cref="_slots"/>), or -1.</summary>
        private int SlotRow(int slotIndex) { int at = slotIndex < 0 ? -1 : _order.IndexOf(slotIndex); return at < 0 ? -1 : Head + at; }
        /// <summary>The list row of a quick save (its index in <see cref="_quick"/>), or -1.</summary>
        private int QuickRow(int quickIndex) { int at = quickIndex < 0 ? -1 : _order.IndexOf(~quickIndex); return at < 0 ? -1 : Head + at; }
        private void RefreshIndex(int? select = null, string? selectQuick = null)
        {
            _list.itemsSource = new RowIndices(Head + _order.Count);
            int index = select.HasValue ? SlotRow(_slots.IndexOf(select.Value)) : -1;
            int quick = selectQuick != null ? QuickRow(_quick.FindIndex(entry => entry.Id == selectQuick)) : -1;
            _list.selectedIndex = quick >= 0 ? quick : index >= 0 ? index
                : _list.itemsSource.Count > 0 ? 0 : -1;
            if (_list.selectedIndex >= 0) ScrollListTo(_list.selectedIndex);
            if (!_menu) _list.Focus();
            SetZone(Zone.List, 0);
            UpdateActions();
        }

        private void ScrollListTo(int index)
        {
            _programmaticScroll = true;
            try { _list.ScrollToItem(index); }
            finally { _programmaticScroll = false; }
        }

        private void MarkListScrolled()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            _lastRowClickIndex = -1;
            _lastListScrollTime = now;
            if (_suppressItemsChosenUntil < now + ScrollSuppressSeconds)
                _suppressItemsChosenUntil = now + ScrollSuppressSeconds;
        }

        private void ResetRows()
        {
            ++_generation;
            _slots.Clear(); _quick.Clear(); _order.Clear(); _entries.Clear(); _pages.Clear(); _loadedPages.Clear();
            _latest = null;
            _lastRowClickIndex = -1;
            _lastListScrollTime = -10;
            _lastNonRowClickTime = -10;
            _list.itemsSource = null;
            Cancel();
        }

        /// <summary>What a list row shows: <c>~q</c> a quick save, <c>i</c> a numbered slot, or null for "New save" and
        /// rows outside the list.</summary>
        private int? RowAt(int index) => index < Head || index - Head >= _order.Count ? null : _order[index - Head];
        private SaveEntry? Entry(int index) => RowAt(index) is not { } row ? null
            : row < 0 ? _quick[~row]
            : _entries.TryGetValue(row, out var entry) ? entry : null;

        private VisualElement MakeRow()
        {
            var row = new Row();
            row.RegisterCallback<PointerDownEvent>(e => OnRowPointerDown(row, e));
            return row;
        }

        private void OnRowPointerDown(Row row, PointerDownEvent e)
        {
            if (e.button != 0 || !Idle || row.Index < 0) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now - _lastListScrollTime < ScrollSuppressSeconds)
            {
                _lastRowClickIndex = -1;
                return;
            }
            float scrollY = _listScroll?.scrollOffset.y ?? 0f;
            bool matchedPair = row.Index == _lastRowClickIndex
                && now - _lastRowClickTime <= DoubleClickSeconds
                && Vector2.Distance(e.position, _lastRowClickPos) <= DoubleClickRadius
                && Mathf.Abs(scrollY - _lastRowClickScrollY) <= 1f;
            bool directDouble = e.clickCount == 2 && _lastRowClickIndex < 0
                && now - _lastNonRowClickTime > DoubleClickSeconds;
            if (!matchedPair && !directDouble)
            {
                _lastRowClickIndex = row.Index;
                _lastRowClickTime = now;
                _lastRowClickPos = e.position;
                _lastRowClickScrollY = scrollY;
                return;
            }
            _lastRowClickIndex = -1;
            if (_list.selectedIndex != row.Index) _list.selectedIndex = row.Index;
            _suppressItemsChosenUntil = now + 0.35;
            e.StopImmediatePropagation();
            ActivateRowByMouse(row.Index, e.position);
        }

        private void ActivateRowByMouse(int index, Vector2 pointer)
        {
            if (!Idle) return;
            if (_menu && _zone != Zone.List) SetZone(Zone.List, 0);
            var entry = Entry(index);
            if (_saving)
            {
                if (index == 0) Save?.Invoke(null);
                else if (entry != null && entry.Id != "0")
                    Ask("Overwrite this save?", "Overwrite", () => Save?.Invoke(entry), acceptFirst: false, pointer: pointer, openedOnPointerDown: true);
                return;
            }
            TryLoad(entry, pointer: pointer, doubleClick: true, openedOnPointerDown: true);
        }

        private void BindRow(VisualElement element, int index)
        {
            var row = (Row)element;
            row.Unbind();
            row.Index = index;
            row.SetSelected(_list.selectedIndex);
            var entry = Entry(index);
            if (_saving && index == 0)
            {
                row.Picture.style.display = DisplayStyle.None;
                row.Heading.text = "New save";
                row.Subtitle.text = _book ? "Create a new Classic save slot" : "Create a new Anywhere save slot";
                return;
            }
            if (entry == null)
            {
                row.Picture.style.display = DisplayStyle.Flex;
                if (RowAt(index) is not { } slotIndex || slotIndex < 0) return;
                row.Heading.text = _loadedPages.Contains(slotIndex / PageSize)
                    ? "Save unavailable" : $"Save {_slots[slotIndex]}";
                FetchPage(slotIndex / PageSize);
                return;
            }
            if (entry.Damaged)
            {
                row.Picture.style.display = DisplayStyle.None;
                row.Heading.text = SaveRules.RowHeading(entry, "");
                row.Subtitle.text = $"Cannot be loaded  ·  {SavedAt(entry)}";
                return;
            }
            row.Picture.style.display = DisplayStyle.Flex;
            row.Heading.text = SaveRules.RowHeading(entry, Location(entry));
            // the player's note, on its own line under the name (lane B473); nothing shows without one
            row.Memo.text = entry.Note;
            Show(row.Memo, entry.Note.Length != 0);
            // a renamed numbered save (or a legacy quick save with no Q number) still says what it is
            string kind = SaveRules.RowKindPrefix(entry);
            row.Subtitle.text = $"{kind}{PlayTime(entry)}  ·  {SavedAt(entry)}{(entry is { Stock: false, Pinned: true } ? "  ·  Pinned" : "")}";
            if (_thumbnail?.Invoke(entry) is { } image) row.Picture.image = image;
            else if (_library != null) FillRowPicture(row, entry);
        }

        private async void FillRowPicture(Row row, SaveEntry entry)
        {
            if (entry.Damaged) return;
            int binding = row.Binding;
            var bytes = await PictureBytes(entry);
            if (row.Binding == binding) row.Picture.image = DecodePicture(bytes);
        }

        private async Task<byte[]> PictureBytes(SaveEntry entry)
        {
            if (_library is not { } library) return Array.Empty<byte>();
            bool japanese = _japanese;
            try { return await Task.Run(() => library.ReadPicture(entry, japanese)); }
            catch (Exception) { return Array.Empty<byte>(); }
        }

        private static Texture2D? DecodePicture(byte[] bytes)
        {
            if (bytes.Length == 0) return null;
            var texture = new Texture2D(2, 2);
            if (ImageConversion.LoadImage(texture, bytes, true)) return texture;
            UnityEngine.Object.Destroy(texture);
            return null;
        }

        private async void FillSelectedPicture(SaveEntry entry)
        {
            int generation = _generation;
            var bytes = await PictureBytes(entry);
            if (generation != _generation || !ReferenceEquals(entry, _shown)) return;
            if (DecodePicture(bytes) is not { } image) return;
            if (_picture.image != null) UnityEngine.Object.Destroy(_picture.image);
            _picture.image = image;
            _pictureFrame.style.display = DisplayStyle.Flex;
            UpdatePictureSize();
        }

        private async void FetchPage(int page)
        {
            if (_library is not { } library || !_pages.Add(page)) return;
            int generation = _generation, start = page * PageSize;
            bool classic = _book;
            var slots = _slots.GetRange(start, Math.Min(PageSize, _slots.Count - start));
            try
            {
                var results = await Task.Run(() => library.ReadSlotPage(classic, slots, 0, slots.Count));
                if (generation != _generation) return;
                foreach (var entry in results)
                    if (int.TryParse(entry.Id, out int slot)) _entries[start + slots.IndexOf(slot)] = entry;
                _loadedPages.Add(page);
                _list.RefreshItems();
                UpdateActions();
            }
            catch (Exception e) { if (generation == _generation) _status.text = e.Message; }
        }

        internal void Submit()
        {
            if (_externalBusy || _busy || !_active) return;
            if (Confirming)
            {
                // Tab can move focus without Left/Right. The Esc menu's popup never focuses a button (Ask skips it),
                // so a leftover list focus must not answer Delete or Overwrite (UI-6). Focus overrides the highlight
                // only when this popup itself holds one of its two buttons, and never in menu mode.
                bool accept = ConfirmChoice(_confirmAccept, _menu, _accept.focusController?.focusedElement, _accept, _cancel);
                if (accept) Accept(); else Cancel();
                return;
            }
            var entry = Entry(_list.selectedIndex);
            if (_saving)
            {
                if (_list.selectedIndex == 0) Save?.Invoke(null);
                else if (entry != null && entry.Id != "0") Ask("Overwrite this save?", "Overwrite", () => Save?.Invoke(entry));
            }
            else TryLoad(entry);
        }

        private void TryLoad(SaveEntry? entry, Vector2? pointer = null, bool doubleClick = false, bool openedOnPointerDown = false)
        {
            if (entry == null || !Idle) return;
            if (entry.Damaged) { _status.text = DamagedText + ". It cannot be loaded."; return; }
            if (_menu && _loadReason.Length != 0) { _status.text = SaveRules.Refusal("Loading", _loadReason); return; }
            string prompt = _menu && LoadPrompt != null ? LoadPrompt(entry)
                : entry.ShortName.Length != 0 ? $"Load {SaveRules.DisplayName(entry)}? Unsaved progress will be lost."
                : "Load this save? Unsaved progress will be lost.";
            if (doubleClick && SaveRules.InstantDoubleClickLoad(_menu, _saving, prompt))
            {
                Load?.Invoke(entry);
                return;
            }
            Ask(prompt, "Load", () => Load?.Invoke(entry), acceptFirst: true, pointer: pointer, openedOnPointerDown: openedOnPointerDown);
        }

        internal const string DamagedText = "The file is empty or cut short, and there is no backup";
        /// <summary>Self-checks: whether the highlighted row is a damaged slot.</summary>
        internal bool SelectedDamaged => Entry(_list.selectedIndex) is { Damaged: true };
        internal string Status => _status.text;

        private void Copy()
        {
            if (!Idle || _library == null) return;
            KeepAs(new SaveEntry { id = "0", Stock = true, Classic = _book });
        }

        /// <summary>"Keep as a save": the highlighted autosave or quick save, copied to the next free numbered slot of
        /// its own book and highlighted there.</summary>
        private void KeepSelected()
        {
            if (!Idle || !_anywhereOn || !CanKeep(Entry(_list.selectedIndex))) return;
            KeepAs(Entry(_list.selectedIndex)!);
        }

        private static bool CanKeep(SaveEntry? entry) => entry is { Damaged: false } && (!entry.Stock || entry.Id == "0");
        private static void Apply(Button button, SaveRules.ActionState state, bool available)
        {
            Text(button, state.Text);
            Show(button, state.Shown);
            button.SetEnabled(state.Enabled && available);
        }

        private async void KeepAs(SaveEntry entry)
        {
            if (_library is not { } library) return;
            _busy = true; UpdateActions();
            int generation = _generation;
            PartyReadCountForTest++;
            try
            {
                var copy = await Task.Run(() => library.KeepAsSave(entry));
                if (generation != _generation) return;
                _busy = false;
                string sourceName = entry.ShortName.Length != 0 ? entry.ShortName + " " : "";
                _afterReload = $"Kept {sourceName}as {(copy.Classic ? "Classic" : "Anywhere")} save {copy.Id}.";
                SwitchBook(copy.Classic, int.Parse(copy.Id, CultureInfo.InvariantCulture));
            }
            catch (Exception e) { if (generation == _generation) { _busy = false; _status.text = e.Message; UpdateActions(); } }
        }

        private static bool CanRename(SaveEntry? entry) => entry is { Damaged: false } && (!entry.Stock || entry.Id != "0");
        private static bool CanDelete(SaveEntry? entry) => entry != null && (!entry.Stock || entry.Id != "0");

        private void RenameSelected()
        {
            if (!Idle || _library == null || Entry(_list.selectedIndex) is not { } entry || !CanRename(entry)) return;
            string target = SaveRules.DisplayName(entry);
            string done = entry.ShortName.Length != 0 ? $"Renamed {entry.ShortName}." : "Renamed.";
            Ask($"A new name for {target}:", "Rename", () =>
            {
                string name = _name.value; // read here, on the main thread: the write runs on a worker
                Write(entry, library => library.Rename(entry, name), done);
            });
            _typingNote = false;
            OpenBox(entry.Stock && !entry.Named || entry.Label == SaveLibrary.QuickLabel ? "" : entry.Label, SaveLibrary.MaxLabel);
        }

        /// <summary>
        /// Menu mode (lane B473): a note for the highlighted save, typed in the box the rename uses; an empty box clears
        /// it. The note is the sidecar's: the game's file is never touched.
        /// </summary>
        private void NoteSelected()
        {
            if (!Idle || _library == null || Entry(_list.selectedIndex) is not { } entry || !CanRename(entry)) return;
            Ask(SaveRules.NotePrompt(entry), "Save note", () =>
            {
                string note = SaveLibrary.CleanNote(_name.value); // read here, on the main thread: the write runs on a worker
                if (note == entry.Note) return; // the note as it was: nothing to write
                Write(entry, library => library.SetNote(entry, note), SaveRules.NoteNotice(entry, note.Length == 0));
            });
            _typingNote = true;
            OpenBox(entry.Note, SaveLibrary.MaxNote);
        }

        /// <summary>Shows the text box in the confirmation card with <paramref name="text"/> in it (the rename's name, or
        /// a note): from then on letters are the box's, and Enter and Escape are the owner's Accept and Cancel.</summary>
        private void OpenBox(string text, int limit)
        {
            _renaming = true;
            _popupLayoutPasses = 0;
            _name.maxLength = limit;
            _name.SetValueWithoutNotify(text);
            _name.style.display = DisplayStyle.Flex;
            FfxuKeys.SetInputFocusable(_name, true);
            SyncFocusable();
            Highlight();
            LayoutPopup();
            // a moment later: the key that chose the action (C) must not be typed into the box as its first letter
            _name.schedule.Execute(() => { if (_renaming) _name.Focus(); }).StartingIn(80);
        }
        /// <summary>Self-checks: what the open text box holds (a rename's name, or a note).</summary>
        internal void RenameForTest(string name) => _name.SetValueWithoutNotify(name);

        private void ChangeManaged(bool delete)
        {
            if (!Idle || _library == null || Entry(_list.selectedIndex) is not { } entry) return;
            if (delete)
            {
                if (!CanDelete(entry) || entry.Stock && !_menu) return;
                string target = SaveRules.DisplayName(entry);
                string deleted = entry.ShortName.Length != 0 ? $"Deleted {entry.ShortName}." : "Deleted.";
                if (entry.Stock) Ask($"Delete {target}? It is removed from the list.", "Delete save",
                    () => Write(entry, library => library.DeleteNumbered(entry), deleted));
                else Ask($"Delete {target}?", "Delete save", () => Write(entry, library => library.Delete(entry), deleted));
            }
            else if (!entry.Stock)
            {
                if (entry.Note.Length != 0) return; // pinned by its note until the note is cleared (its button waits)
                bool pin = !entry.Kept;
                if (!pin && !_menu) return;
                string tag = entry.ShortName.Length != 0 ? " " + entry.ShortName : "";
                Write(entry, library => library.SetKept(entry, pin),
                    pin ? $"Pinned{tag}: it no longer rotates." : $"Unpinned{tag}: it rotates with the other quick saves.");
            }
        }

        private async void Write(SaveEntry entry, Action<SaveLibrary> change, string done)
        {
            if (_library is not { } library) return;
            int generation = _generation;
            _busy = true; UpdateActions();
            try
            {
                var work = _writing = Task.Run(() => change(library));
                await work;
                if (generation != _generation) return;
                _busy = false;
                _afterReload = done;
                if (entry.Stock) SwitchBook(_book, int.TryParse(entry.Id, NumberStyles.None, CultureInfo.InvariantCulture, out int slot) ? slot : null);
                else SwitchBook(_book, null, entry.Id);
            }
            catch (Exception e)
            {
                if (generation == _generation) { _busy = false; _status.text = e.Message; UpdateActions(); }
            }
        }

        private void UpdateActions()
        {
            var entry = Entry(_list.selectedIndex);
            ShowDetails(entry);
            bool idle = !_externalBusy && !_busy && !Confirming;
            _close.SetEnabled(!_externalBusy && !_busy);
            UpdateTabs();
            bool managed = !_saving && idle && _library != null && entry is { Stock: false };
            if (_menu)
            {
                // the rules are SaveRules.Actions; file actions also need the library (a fixture has none)
                var rules = SaveRules.Actions(entry, _latest != null, _loadReason, _saveReason, _anywhereOn);
                bool files = idle && _library != null;
                Apply(_primary, rules.Load, idle);
                Apply(_keepAs, rules.Keep, files);
                Apply(_rename, rules.Rename, files);
                Apply(_note, rules.Note, files);
                Apply(_keep, rules.Pin, files);
                Apply(_delete, rules.Delete, files);
                Apply(_quickSave, rules.QuickSave, idle);
                Apply(_loadLatest, rules.LoadLatest, idle);
                Highlight();
                return;
            }
            Text(_keep, entry is { Stock: false, Pinned: true } ? "Pinned" : "Pin"); // a note pins too (lane B473)
            _keep.SetEnabled(managed && entry is { Stock: false, Pinned: false });
            _delete.SetEnabled(managed);
            _primary.SetEnabled(idle && (_saving ? _list.selectedIndex == 0 || entry is { Id: not "0" } : entry is { Damaged: false }));
            _copy.SetEnabled(idle && CanCopyAutosave(_slots, _entries));
        }

        /// <summary>Whether the book has a usable autosave (slot 0 can sit anywhere in <see cref="_slots"/> once
        /// slots are ordered newest first).</summary>
        internal static bool CanCopyAutosave(IReadOnlyList<int> slots, IReadOnlyDictionary<int, SaveEntry> entries)
        {
            int index = -1;
            for (int i = 0; i < slots.Count; i++) if (slots[i] == 0) { index = i; break; }
            return index >= 0 && (!entries.TryGetValue(index, out var entry) || entry is { Id: "0", Damaged: false });
        }

        /// <summary>Self-checks: shows a book and highlights one of its saves (a numbered slot by its number, or the
        /// newest quick save for an empty <paramref name="id"/>). False until that row is listed with its header read.</summary>
        internal bool SelectForTest(bool classic, bool stock, string id)
        {
            if (!_active || _externalBusy || _busy || Confirming || _library == null) return false;
            if (_book != classic) { SwitchBook(classic); return false; }
            if (_list.itemsSource == null) return false;
            int index;
            if (!stock)
            {
                index = QuickRow(id.Length == 0 ? (_quick.Count > 0 ? 0 : -1) : _quick.FindIndex(entry => entry.Id == id));
            }
            else
            {
                if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int slot)) return false;
                int slotIndex = _slots.IndexOf(slot);
                if (slotIndex < 0) return false;
                if (!_entries.ContainsKey(slotIndex)) { FetchPage(slotIndex / PageSize); return false; }
                index = SlotRow(slotIndex);
            }
            if (index < 0) return false;
            _list.selectedIndex = index;
            ScrollListTo(index);
            return Entry(index) != null;
        }

        // ---- Self-checks and tests: what the page shows ----
        internal SaveEntry? Selected => Entry(_list.selectedIndex);
        /// <summary>Self-checks (lane B187): each listed save in list order, as "Q-n", "Save n" or "Autosave", with
        /// when it was written (UTC ticks: a quick save's own time, a numbered slot's file time).</summary>
        internal List<(string Name, long Ticks)> RowsForTest(IReadOnlyList<(int Slot, long Ticks)> slotTimes)
        {
            var rows = new List<(string, long)>(_order.Count);
            foreach (int row in _order)
            {
                if (row < 0) { rows.Add((_quick[~row].ShortName, SaveLibrary.SavedTicks(_quick[~row]))); continue; }
                int slot = _slots[row];
                long ticks = 0;
                foreach (var t in slotTimes) if (t.Slot == slot) ticks = t.Ticks;
                rows.Add((slot == 0 ? "Autosave" : "Save " + slot.ToString(CultureInfo.InvariantCulture), ticks));
            }
            return rows;
        }
        internal bool Listed => _active && !_busy && !_externalBusy && _list.itemsSource != null;
        internal bool ClassicBook => _book;
        internal bool TabsEnabled => _anywhere.enabledSelf && _classic.enabledSelf;
        internal int QuickCount => _quick.Count;
        internal int SlotCount => _slots.Count;
        internal string Prompt => _fullPrompt;
        /// <summary>
        /// Which confirm button Submit presses. Menu mode trusts the highlight: the popup never took focus, so a
        /// stale UI Toolkit focus must not answer. Elsewhere, focus overrides only when it is one of the popup's
        /// two buttons (Tab moved it on purpose).
        /// </summary>
        internal static bool ConfirmChoice(bool highlightedAccept, bool menu, Focusable focused,
            VisualElement accept, VisualElement cancel)
        {
            if (!menu && focused == cancel) return false;
            if (!menu && focused == accept) return true;
            return highlightedAccept;
        }

        /// <summary>The confirmation's selected button is the action (Load), not Cancel.</summary>
        internal bool ConfirmAccepts => _confirmAccept;
        internal string ConfirmVerb => _accept.text;
        internal string ZoneName => _zone.ToString();
        internal string LastSavedText => _lastSaved.text;
        /// <summary>
        /// A button by its place: 0 Load, 1 Keep as a save, 2 Rename, 3 Pin, 4 Delete, 5 Quick save, 6 Load the latest
        /// quick save, 7 Note (lane B473; the other numbers stay as they were): its text, whether it is shown, and
        /// whether it can be pressed.
        /// </summary>
        internal (string Text, bool Shown, bool Enabled) ButtonState(int which)
        {
            if (which < 0 || which > 7) return ("", false, false);
            var button = Item(which).Button;
            return (button.text, button.style.display.value != DisplayStyle.None, button.enabledSelf);
        }
        /// <summary>Presses a button as a click does (see <see cref="ButtonState"/> for the numbers).</summary>
        internal void PressForTest(int which)
        {
            if (which < 0 || which > 7) return;
            var (button, press) = Item(which);
            if (Usable(button)) press();
        }
        /// <summary>The button of <see cref="ButtonState"/>'s number: the per-save actions are numbered as they were
        /// before Note, which is drawn between Rename and Pin.</summary>
        private (Button Button, Action Press) Item(int which) => which < 5 || which == 7
            ? _actionItems[which == 7 ? 3 : which < 3 ? which : which + 1]
            : _barItems[which - 5];

        /// <summary>Tests: returns once the last write a button started is on the disk (its error, if any, is shown on
        /// the page, as for the player).</summary>
        internal void WaitForWriteForTest()
        {
            try { _writing?.Wait(); }
            catch (AggregateException) { }
        }

        internal (int Pages, int Headers, int Rows, int Pictures) PagingCounts()
        {
            int rows = 0, pictures = 0;
            _list.Query<Row>().ForEach(row =>
            {
                if (row.Index < 0) return;
                ++rows;
                if (row.Picture.image != null) ++pictures;
            });
            return (_loadedPages.Count, _entries.Count, rows, pictures);
        }

        private void UpdateTabs()
        {
            _classic.EnableInClassList("save-tab-selected", _book);
            _anywhere.EnableInClassList("save-tab-selected", !_book);
            bool canSwitch = _library != null && !_externalBusy && !_busy && !Confirming;
            _classic.SetEnabled(canSwitch);
            _anywhere.SetEnabled(canSwitch);
            if (_saving) _title.text = _book ? "Save game · Classic book" : "Save game · Anywhere book";
        }

        private string Location(SaveEntry entry)
        {
            int? place = entry.Header?.Place;
            if (!place.HasValue) return "Unknown location";
            var name = _placeName?.Invoke(place.Value);
            return string.IsNullOrWhiteSpace(name) ? $"Location {place}" : name;
        }

        /// <summary>"Anywhere quick save Q-23", "Classic autosave", "Anywhere save 2".</summary>
        private static string Kind(SaveEntry entry) => SaveRules.DetailKind(entry);

        private static string SavedAt(SaveEntry entry) => DateTimeOffset.TryParse(entry.saved, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var date) ? date.LocalDateTime.ToString("g") : "Unknown date";

        private static string PlayTime(SaveEntry entry) => entry.Header is { } h
            ? $"{h.PlaySeconds / 3600:D2}:{h.PlaySeconds / 60 % 60:D2}:{h.PlaySeconds % 60:D2}" : "—";

        private async void ShowDetails(SaveEntry? entry)
        {
            if (ReferenceEquals(entry, _shown))
            {
                if (entry == null) ShowEmptyDetails();
                return;
            }
            _shown = entry;
            if (_picture.image != null) UnityEngine.Object.Destroy(_picture.image);
            _picture.image = null;
            _pictureFrame.style.display = DisplayStyle.None;
            _partyTable.style.display = DisplayStyle.None;
            _partyError.style.display = DisplayStyle.None;
            _partyNames.Clear();
            PartyFrontLineForTest = 0;

            if (entry == null)
            {
                ShowEmptyDetails();
                return;
            }
            if (entry.Damaged)
            {
                Show(_detailContent, false);
                Show(_detailEmpty, false);
                Show(_detailDamaged, true);
                _damagedTitle.text = SaveRules.DisplayName(entry);
                _damagedSub.text = $"{(entry.Classic ? "Classic" : "Anywhere")}  ·  {SavedAt(entry)}";
                _damagedBody.text = DamagedText + ".\n"
                    + (entry.Id == "0"
                        ? "The game writes a new autosave when you enter the next area."
                        : "Saving over it replaces it.");
                return;
            }

            Show(_detailEmpty, false);
            Show(_detailDamaged, false);
            Show(_detailContent, true);

            if (_thumbnail?.Invoke(entry) is { } image)
            {
                _picture.image = image;
                _pictureFrame.style.display = DisplayStyle.Flex;
                UpdatePictureSize();
            }

            _detailPlace.text = Location(entry);
            _detailSub.text = $"{Kind(entry)}  ·  {SavedAt(entry)}";
            _detailMemo.text = entry.Note; // the player's note, as plain text (lane B473)
            Show(_detailMemo, entry.Note.Length != 0);
            // where the save loads (lane B546: a save made in a cutscene says so; a Classic save has no note)
            _detailNote.text = SaveRules.DetailNote(entry);
            Show(_detailNote, _detailNote.text.Length != 0);

            _metaPlayValue.text = PlayTime(entry);
            _metaGilValue.text = entry.Header is { } header ? header.Gil.ToString("N0") : "—";

            if (_library is not { } library) return;
            FillSelectedPicture(entry);
            int generation = _generation;
            PartyReadCountForTest++;
            try
            {
                var party = await Task.Run(() => library.ReadParty(entry));
                if (generation != _generation || !ReferenceEquals(entry, _shown)) return;
                PopulatePartyTable(party);
            }
            catch (Exception e)
            {
                if (generation == _generation && ReferenceEquals(entry, _shown))
                {
                    _partyTable.style.display = DisplayStyle.None;
                    _partyError.text = $"Party details unavailable: {e.Message}";
                    _partyError.style.display = DisplayStyle.Flex;
                }
            }
        }

        private void ShowEmptyDetails()
        {
            Show(_detailContent, false);
            Show(_detailDamaged, false);
            Show(_detailEmpty, true);
            if (_saving && _list.selectedIndex == 0)
            {
                _emptyTitle.text = "New save";
                _emptySub.text = _book
                    ? "Creates a new numbered save in the Classic book."
                    : "Creates a new numbered save in the Anywhere book.";
            }
            else
            {
                _emptyTitle.text = _slots.Count + _quick.Count == 0 ? "No saves in this book" : "No save selected";
                _emptySub.text = _slots.Count + _quick.Count == 0
                    ? (_book ? "Saves made at a save sphere in the Classic book appear here."
                             : "Quick saves and saves made in the Anywhere book appear here.")
                    : "Select a save from the list to inspect its details.";
            }
        }

        private void PopulatePartyTable(IReadOnlyList<SavedPartyMember> party)
        {
            _partyNames.Clear();
            PartyFrontLineForTest = 0;
            if (party.Count == 0)
            {
                _partyTable.style.display = DisplayStyle.None;
                return;
            }
            bool hasMp = false;
            for (int i = 0; i < party.Count; i++)
                if (party[i].MaxMp > 0 || party[i].Mp > 0) { hasMp = true; break; }
            Show(_partyHeadMp, hasMp);
            while (_partyRows.Count < party.Count)
            {
                var row = new PartyRow();
                _partyRows.Add(row);
                _partyRowsHost.Add(row);
            }
            int frontLine = 0;   // the front line's rows come first: where the reserve's begin
            for (int i = 0; i < _partyRows.Count; i++)
            {
                if (i >= party.Count) { _partyRows[i].style.display = DisplayStyle.None; continue; }
                var member = party[i];
                var memberName = _decode?.Invoke(member);
                if (string.IsNullOrEmpty(memberName)) memberName = $"Party member {member.Id + 1}";
                _partyNames.Add(memberName);
                if (member.FrontLine) frontLine = i + 1;
                _partyRows[i].style.display = DisplayStyle.Flex;
                _partyRows[i].Bind(memberName, member, (i & 1) == 1, hasMp);
            }
            PartyFrontLineForTest = frontLine;
            // Lane B420: the front line and the reserve apart. The rule sits in the rows host after the last front-line
            // row (the rows are recycled in order), and is shown only when both sides have a row.
            bool apart = frontLine > 0 && frontLine < party.Count;
            if (apart)
            {
                if (_partyDivider.parent == _partyRowsHost) _partyRowsHost.Remove(_partyDivider);
                _partyRowsHost.Insert(frontLine, _partyDivider);
            }
            Show(_partyDivider, apart);
            _partyTable.style.display = DisplayStyle.Flex;
        }

        // ---- Pure popup placement & note-wrapping rules (unit-tested in AnywhereLoadPopupTests) ----

        /// <summary>The widest the popup's note line may be (logical px): a long note reads in a few lines, never seven
        /// one-word ones. Lane B546 review: the cap was the shorter of the heading and the button row, so a short
        /// question ("Load Q-4?") squeezed a long note onto a dozen-plus-two-word lines.</summary>
        internal const float PopupNoteMaxWidthCap = 380f;

        /// <summary>Maximum width for the popup's smaller note line: its text at a sane width (the widest run up to
        /// <see cref="PopupNoteMaxWidthCap"/>), never wider than the card may be at this window
        /// (<paramref name="scrimWidth"/> less the card's padding and border, 40 px) and never narrower than the
        /// button row, so the card is at least as wide as its buttons. The heading and buttons do not cap it: the
        /// card sizes to its text.</summary>
        internal static float PopupNoteMaxWidth(float noteWidestWidth, float buttonsWidth, float scrimWidth)
        {
            float room = Mathf.Min(PopupNoteMaxWidthCap, Mathf.Max(1f, scrimWidth - PopupMargin * 2f - 40f));
            float cap = Mathf.Min(Mathf.Max(noteWidestWidth, 1f), room);
            return Mathf.Max(cap, Mathf.Min(buttonsWidth, Mathf.Max(1f, scrimWidth - PopupMargin * 2f - 40f)));
        }

        /// <summary>Computes the popup card's top-left inside <paramref name="bounds"/> so the default button's centre
        /// (<paramref name="buttonCenterLocal"/>) lands on <paramref name="pointer"/>, clamped inside bounds.</summary>
        internal static Vector2 PlacePopupAtPointer(Rect bounds, Vector2 popupSize, Vector2 buttonCenterLocal, Vector2 pointer, float margin = PopupMargin)
        {
            float desiredX = pointer.x - buttonCenterLocal.x;
            float desiredY = pointer.y - buttonCenterLocal.y;
            float minX = bounds.xMin + margin;
            float maxX = Mathf.Max(minX, bounds.xMax - margin - popupSize.x);
            float minY = bounds.yMin + margin;
            float maxY = Mathf.Max(minY, bounds.yMax - margin - popupSize.y);
            return new Vector2(Mathf.Clamp(desiredX, minX, maxX), Mathf.Clamp(desiredY, minY, maxY));
        }

        /// <summary>Computes the popup card's top-left centred over <paramref name="target"/>, clamped inside <paramref name="bounds"/>.</summary>
        internal static Vector2 PlacePopupCentered(Rect bounds, Vector2 popupSize, Rect target, float margin = PopupMargin)
        {
            float desiredX = target.center.x - popupSize.x * 0.5f;
            float desiredY = target.center.y - popupSize.y * 0.5f;
            float minX = bounds.xMin + margin;
            float maxX = Mathf.Max(minX, bounds.xMax - margin - popupSize.x);
            float minY = bounds.yMin + margin;
            float maxY = Mathf.Max(minY, bounds.yMax - margin - popupSize.y);
            return new Vector2(Mathf.Clamp(desiredX, minX, maxX), Mathf.Clamp(desiredY, minY, maxY));
        }

        private void Ask(string text, string verb, Action action, bool acceptFirst = false, Vector2? pointer = null, bool openedOnPointerDown = false)
        {
            if (pointer == null && _mouseButtonPointer.HasValue && _mouseButtonFrame == Time.frameCount)
                pointer = _mouseButtonPointer;
            _mouseButtonPointer = null;

            _confirm = action;
            _fullPrompt = text;
            var (heading, note) = SaveRules.SplitPrompt(text);
            _confirmHeading.text = heading;
            _confirmHeading.EnableInClassList("save-confirm-heading-wrap", heading.Length > 34);
            _confirmNote.text = note;
            bool hasNote = note.Length != 0;
            Show(_confirmNote, hasNote);
            // No initial cap while hidden (opacity 0): LayoutPopup measures the note's widest run, then caps it to a
            // sane width before the card is shown (lane B546 review: the old 140px start, refined only to the
            // heading's width, left long notes wrapping word by word).
            _confirmNote.style.maxWidth = StyleKeyword.None;

            _accept.text = verb;
            bool danger = verb.StartsWith("Delete", StringComparison.OrdinalIgnoreCase)
                || verb.StartsWith("Overwrite", StringComparison.OrdinalIgnoreCase);
            _accept.EnableInClassList("save-button-danger", danger);
            _accept.EnableInClassList("save-button-primary", !danger);

            // A load starts on Load, on keyboard, mouse and pad. Delete, overwrite and rename stay on Cancel.
            _confirmAccept = acceptFirst;
            _popupPointer = pointer;
            _guardOpeningRelease = openedOnPointerDown;
            _popupLayoutPasses = 0;

            _confirmCard.style.opacity = 0f;
            _confirmCard.style.width = StyleKeyword.None; // a previous rename's box width must not pin this card (lane B546 review)
            _confirmScrim.style.display = DisplayStyle.Flex;
            _body.AddToClassList("save-body-dimmed");
            _list.SetEnabled(false);
            SyncFocusable();
            UpdateActions();
            if (!_menu) (_confirmAccept ? _accept : _cancel).Focus();

            // Fresh clickables so a previous list gesture never leaks into the popup.
            _cancel.clickable = new Clickable(Cancel);
            _accept.clickable = new Clickable(Accept);
            Highlight();
            LayoutPopup();
        }

        private void LayoutPopup()
        {
            if (!Confirming || _confirmScrim.style.display.value == DisplayStyle.None) return;
            if (_popupLayoutPasses >= 3 && _confirmCard.style.opacity.keyword != StyleKeyword.Null && _confirmCard.style.opacity.value >= 0.99f)
                return;

            bool changed = false;
            if (_renaming)
            {
                // the card sizes to its text box (lane B546 review: the note's cap squeezed the card under it)
                float nameW = _name.layout.width;
                float cardW = _confirmCard.layout.width;
                if (nameW > 1f && cardW > 1f && Mathf.Abs(cardW - nameW) > 0.5f)
                {
                    _confirmCard.style.width = nameW;
                    changed = true;
                }
            }
            else if (_confirmNote.style.display.value != DisplayStyle.None)
            {
                float nw = _confirmNote.layout.width;
                float bw = _confirmButtons.layout.width;
                float sw = _confirmScrim.layout.width;
                if (nw > 1f && bw > 1f && sw > 1f)
                {
                    float cap = PopupNoteMaxWidth(nw, bw, sw);
                    float current = _confirmNote.style.maxWidth.keyword == StyleKeyword.Null
                        ? -1f : _confirmNote.style.maxWidth.value.value;
                    if (Mathf.Abs(current - cap) > 0.5f)
                    {
                        _confirmNote.style.maxWidth = cap;
                        changed = true;
                    }
                }
            }

            var scrimBounds = _confirmScrim.worldBound;
            var cardBounds = _confirmCard.worldBound;
            if (scrimBounds.width <= 1f || scrimBounds.height <= 1f || cardBounds.width <= 1f || cardBounds.height <= 1f) return;

            var defaultButton = _confirmAccept ? _accept : _cancel;
            var btnBounds = defaultButton.worldBound;
            if (btnBounds.width <= 1f || btnBounds.height <= 1f) return;

            var localBounds = new Rect(0f, 0f, scrimBounds.width, scrimBounds.height);
            Vector2 pos;
            if (_popupPointer is { } pointer)
            {
                Vector2 btnCenterLocal = btnBounds.center - cardBounds.position;
                Vector2 localPointer = pointer - scrimBounds.position;
                pos = PlacePopupAtPointer(localBounds, cardBounds.size, btnCenterLocal, localPointer, PopupMargin);
            }
            else
            {
                var listBounds = _list.worldBound;
                var target = listBounds.width > 1f && listBounds.height > 1f
                    ? new Rect(listBounds.position - scrimBounds.position, listBounds.size)
                    : localBounds;
                pos = PlacePopupCentered(localBounds, cardBounds.size, target, PopupMargin);
            }

            if (_confirmCard.style.left.keyword == StyleKeyword.Null || Mathf.Abs(_confirmCard.style.left.value.value - pos.x) > 0.5f)
            {
                _confirmCard.style.left = pos.x;
                changed = true;
            }
            if (_confirmCard.style.top.keyword == StyleKeyword.Null || Mathf.Abs(_confirmCard.style.top.value.value - pos.y) > 0.5f)
            {
                _confirmCard.style.top = pos.y;
                changed = true;
            }
            if (changed) _popupLayoutPasses++;
            if (_confirmCard.style.opacity.keyword == StyleKeyword.Null || _confirmCard.style.opacity.value < 0.99f)
            {
                _confirmCard.style.opacity = 1f;
                if (!_menu && !_renaming) defaultButton.Focus();
            }
        }

        internal void ToggleConfirm()
        {
            if (!Confirming || _renaming) return;
            _confirmAccept = !_confirmAccept;
            if (!_menu) (_confirmAccept ? _accept : _cancel).Focus();
            Highlight();
        }

        internal void Accept()
        {
            if (!_active || _externalBusy || _busy) { Cancel(); return; }
            var action = _confirm;
            Cancel();
            action?.Invoke();
        }
        internal void Cancel()
        {
            bool wasConfirming = Confirming;
            _confirm = null;
            _fullPrompt = "";
            _popupPointer = null;
            _guardOpeningRelease = false;
            _confirmScrim.style.display = DisplayStyle.None;
            _body.RemoveFromClassList("save-body-dimmed");
            _cancel.clickable = null;
            _accept.clickable = null;
            if (_renaming) { _renaming = false; _name.style.display = DisplayStyle.None; FfxuKeys.SetInputFocusable(_name, false); }
            _list.SetEnabled(true);
            SyncFocusable();
            UpdateActions();
            if (wasConfirming && !_menu) _list.Focus();
        }

        internal void Operation(bool busy, string? status = null)
        {
            _externalBusy = busy;
            if (status != null) _status.text = status;
            if (busy && Confirming) Cancel();
            // Lane B140: a view that is down has no actions to refresh (1.6-1.7 ms on every quick save's toast, the
            // frame's largest cost after the picture); it refreshes them when it comes up (Open, OpenMenu)
            if (_active) UpdateActions();
        }

        /// <summary>The game's controls on this screen (the owner, 2026-12-04: "I would like to be able to press 'c'
        /// (confirm)"): Up and Down move through the saves, Left and Right switch the book, Confirm
        /// chooses (the highlighted save, or "New save"), and a confirmation takes Left/Right to pick Cancel or the
        /// action. Back stays with the caller. Called once a frame by the screen's owner with that frame's presses.
        /// In menu mode (the Esc menu's Saves page) Up from the first save reaches the action bar, and Confirm on a
        /// save reaches its actions; Left and Right pick one there, Confirm presses it.</summary>
        internal void Navigate(bool up, bool down, bool left, bool right, bool confirm)
        {
            if (!_active || _externalBusy || _busy) return;
            if (Confirming)
            {
                if (_renaming) return; // the owner sends Enter as Accept and Escape as Cancel
                if (left || right)
                {
                    _confirmAccept = right;
                    if (!_menu) (_confirmAccept ? _accept : _cancel).Focus();
                    Highlight();
                }
                else if (confirm) Submit();
                return;
            }
            if (_menu && _zone != Zone.List) { NavigateZone(up, down, left, right, confirm); return; }
            int count = _list.itemsSource?.Count ?? 0;
            if (_menu && up && (count == 0 || _list.selectedIndex <= 0))
            {
                int first = Step(_barItems, -1, 1);
                if (first >= 0) SetZone(Zone.Bar, first);
            }
            else if ((up || down) && count > 0)
            {
                int index = _list.selectedIndex < 0 ? 0 : Math.Clamp(_list.selectedIndex + (down ? 1 : -1), 0, count - 1);
                if (index != _list.selectedIndex) { _list.selectedIndex = index; ScrollListTo(index); }
                if (!_menu) _list.Focus();
            }
            // lane B187: the save screen switches books too, so a sphere can save to either book after any load
            // Left: the Anywhere tab, Right: the Classic tab (their order on screen); only a change reads the list again
            else if (left != right && _book != right) SwitchBook(right);
            else if (confirm && _menu)
            {
                if (Entry(_list.selectedIndex) == null) return;
                int first = Step(_actionItems, -1, 1);
                if (first >= 0) SetZone(Zone.Actions, first);
            }
            else if (confirm && _list.selectedIndex >= 0) Submit();
        }

        private void NavigateZone(bool up, bool down, bool left, bool right, bool confirm)
        {
            var items = _zone == Zone.Bar ? _barItems : _actionItems;
            if (!Usable(items[_zoneIndex].Button))
            {
                int next = Step(items, -1, 1);
                if (next < 0) { SetZone(Zone.List, 0); return; }
                SetZone(_zone, next);
            }
            if (left || right)
            {
                int next = Step(items, _zoneIndex, right ? 1 : -1);
                if (next >= 0) SetZone(_zone, next);
            }
            else if (_zone == Zone.Bar ? down : up) SetZone(Zone.List, 0);
            else if (confirm) items[_zoneIndex].Press();
        }

        private static bool Usable(Button button) => button.enabledSelf && button.style.display.value != DisplayStyle.None;
        /// <summary>The next usable button from <paramref name="from"/> (-1: the first), or -1 when there is none.</summary>
        private static int Step(List<(Button Button, Action Press)> items, int from, int direction)
        {
            for (int i = from + direction; i >= 0 && i < items.Count; i += direction)
                if (Usable(items[i].Button)) return i;
            return -1;
        }

        private void SetZone(Zone zone, int index)
        {
            _zone = _menu ? zone : Zone.List; _zoneIndex = index;
            Highlight();
        }

        private void Highlight()
        {
            for (int i = 0; i < _barItems.Count; i++)
                _barItems[i].Button.EnableInClassList("save-button-selected", _menu && !Confirming && _zone == Zone.Bar && i == _zoneIndex);
            for (int i = 0; i < _actionItems.Count; i++)
                _actionItems[i].Button.EnableInClassList("save-button-selected", _menu && !Confirming && _zone == Zone.Actions && i == _zoneIndex);
            _cancel.EnableInClassList("save-button-selected", Confirming && !_renaming && !_confirmAccept);
            _accept.EnableInClassList("save-button-selected", Confirming && !_renaming && _confirmAccept);
            int state = _renaming ? _typingNote ? 5 : 3 : Confirming ? 2 : _zone != Zone.List ? 1 : _pad && CloseAll != null ? 4 : 0;
            _keys.Show(_hintSets[_pad ? _playStation ? 2 : 1 : 0][state]);
        }

        /// <summary>Lane B453: the top-right × (and the pad's Start, via the owner): closes the whole Esc menu where the
        /// owner says so (<see cref="CloseAll"/>), else leaves the page.</summary>
        private void CloseClicked()
        {
            if (_externalBusy || _busy) return;
            if (Confirming) Cancel();
            if (CloseAll?.Invoke() == true) return;
            ClosePage();
        }

        /// <summary>The top-right [X] button: leaves the page directly (never dual-use for cancelling a confirm).</summary>
        internal void ClosePage()
        {
            if (_externalBusy || _busy) return;
            if (Confirming) Cancel();
            if (Closed == null) Hide(); else Closed();
        }

        internal void GoBack()
        {
            if (Confirming) Cancel();
            else if (_menu && _zone != Zone.List) SetZone(Zone.List, 0);
            else if (!_externalBusy && !_busy) { if (Closed == null) Hide(); else Closed(); }
        }

        internal void Hide()
        {
            _active = false; _busy = false; _externalBusy = false; ResetRows();
            _afterReload = "";
            _typingNote = false;
            if (panel?.focusController?.focusedElement is VisualElement focused && (focused == this || Contains(focused)))
                focused.Blur();
            _list.focusable = false;
            FfxuKeys.SetInputFocusable(_name, false);
            foreach (var button in this.Query<Button>().ToList()) button.focusable = false;
            style.display = DisplayStyle.None;
        }

        private sealed class PartyRow : VisualElement
        {
            private readonly Label _name, _slv, _hp, _mp;
            internal PartyRow()
            {
                AddToClassList("save-party-row");
                _name = Ui.Label(this, "save-party-name");
                _slv = Ui.Label(this, "save-party-slv");
                _hp = Ui.Label(this, "save-party-hp");
                _mp = Ui.Label(this, "save-party-mp");
            }
            internal void Bind(string memberName, SavedPartyMember member, bool alt, bool showMp)
            {
                EnableInClassList("save-party-row-alt", alt);
                _name.text = memberName;
                _slv.text = member.SphereLevels.ToString(CultureInfo.InvariantCulture);
                _hp.text = $"{member.Hp:N0}/{member.MaxHp:N0}";
                _hp.EnableInClassList("save-party-ko", member.Hp == 0);
                Show(_mp, showMp);
                if (showMp) _mp.text = member.MaxMp == 0 && member.Mp == 0 ? "—" : $"{member.Mp:N0}/{member.MaxMp:N0}";
            }
        }

        private sealed class Row : VisualElement
        {
            internal readonly Image Picture = new() { scaleMode = ScaleMode.ScaleToFit };
            internal readonly Label Heading, Memo, Subtitle;
            internal int Index = -1;
            internal int Binding;
            internal Row()
            {
                AddToClassList("ui-row");
                AddToClassList("save-row");
                style.height = RowHeight - 2;
                Picture.AddToClassList("save-row-picture");
                Picture.style.width = 120; Picture.style.height = 68; Picture.style.flexShrink = 0;
                Add(Picture);
                var text = new VisualElement { pickingMode = PickingMode.Ignore };
                text.AddToClassList("save-row-text");
                Add(text);
                Heading = Ui.Label(text, "save-row-heading");
                Memo = Ui.Label(text, "save-row-note"); // the player's note (lane B473): shown only with one
                Memo.style.display = DisplayStyle.None;
                Subtitle = Ui.Label(text, "save-row-subtitle");
            }
            internal void SetSelected(int selected) => EnableInClassList("save-row-selected", Index >= 0 && Index == selected);
            internal void Unbind()
            {
                Index = -1;
                SetSelected(-1);
                ClearPicture();
                Heading.text = Subtitle.text = "";
                Memo.text = "";
                Memo.style.display = DisplayStyle.None;
            }
            internal void ClearPicture()
            {
                ++Binding;
                if (Picture.image is Texture2D image) UnityEngine.Object.Destroy(image);
                Picture.image = null;
            }
        }

        // ListView needs IList; rows use indices, not one allocated object per slot.
        private sealed class RowIndices : IList
        {
            public int Count { get; }
            internal RowIndices(int count) => Count = count;
            public object this[int index] { get => index; set => throw new NotSupportedException(); }
            public bool IsFixedSize => true;
            public bool IsReadOnly => true;
            public bool IsSynchronized => false;
            public object SyncRoot => this;
            public int IndexOf(object value) => value is int i && i >= 0 && i < Count ? i : -1;
            public bool Contains(object value) => IndexOf(value) >= 0;
            public void CopyTo(Array array, int index) { for (int i = 0; i < Count; ++i) array.SetValue(i, index + i); }
            public IEnumerator GetEnumerator() { for (int i = 0; i < Count; ++i) yield return i; }
            public int Add(object value) => throw new NotSupportedException();
            public void Clear() => throw new NotSupportedException();
            public void Insert(int index, object value) => throw new NotSupportedException();
            public void Remove(object value) => throw new NotSupportedException();
            public void RemoveAt(int index) => throw new NotSupportedException();
        }
    }
}
