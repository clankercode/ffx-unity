// FFXU (lane B389, blitz-tech-menu): HP & key-techniques / set-techs footer under bltz0200's tech selection menu,
// and a redesigned Remastered tech selection menu over the game's window 4 keeping every input (keys, pad, mouse).
#nullable enable
using System;
using System.Globalization;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Blitz
{
    public enum BlitzTechCellKind
    {
        Empty = 0,
        Unlearned = 1,
        LearnedAvailable = 2,
        LearnedSet = 3,
        Action = 4,
    }

    public readonly struct BlitzTechCellInfo
    {
        public readonly int TechId;
        public readonly BlitzTechCellKind Kind;
        public readonly short Cost;
        public readonly bool IsKey;
        public readonly bool OverHp;
        public readonly int EquippedSlot;

        public BlitzTechCellInfo(int techId, BlitzTechCellKind kind, short cost, bool isKey, bool overHp, int equippedSlot)
        {
            TechId = techId;
            Kind = kind;
            Cost = cost;
            IsKey = isKey;
            OverHp = overHp;
            EquippedSlot = equippedSlot;
        }
    }

    public readonly struct BlitzTechRemasteredLayout
    {
        public readonly Rect CardRect;
        public readonly float HeaderHeight;
        public readonly float GridWidth;
        public readonly float GridHeight;
        public readonly float RowHeight;
        public readonly float FooterHeight;
        public readonly Rect[] Cells;

        public BlitzTechRemasteredLayout(
            Rect cardRect, float headerHeight, float gridWidth, float gridHeight,
            float rowHeight, float footerHeight, Rect[] cells)
        {
            CardRect = cardRect;
            HeaderHeight = headerHeight;
            GridWidth = gridWidth;
            GridHeight = gridHeight;
            RowHeight = rowHeight;
            FooterHeight = footerHeight;
            Cells = cells;
        }
    }

    /// <summary>
    /// Lane B389 (<c>bltz0200</c> Set Techs):
    /// <list type="bullet">
    /// <item><b>Remastered:</b> replaces the game's crude 3-column grid (window 4, msg 33/34) plus the colliding bare
    /// windows (window 0 set slots, window 5 HP/Key Techniques) with a cohesive FFXU blitz card: clear player/page
    /// header, 3×10 technique grid showing HP cost and learned vs already-set vs key status, Drop Tech / Page toggle
    /// actions, and a dedicated Current HP + Key Techniques + Set Techs (with cost) footer underneath. Keys and pad
    /// continue straight to the game; mouse hover and click drive window 4 through <see cref="MenuList"/>.</item>
    /// <item><b>Classic:</b> keeps the game's own window 4 grid look, hides the colliding bare windows 0 and 5, and
    /// draws a Classic-styled Current HP + Key Techniques + Set Techs (with cost) card cleanly under window 4.</item>
    /// </list>
    /// Strictly read-only: never writes guest memory.
    /// </summary>
    internal sealed class BlitzTechMenu
    {
        internal const float ViewportInset = 8f;
        internal const float ClassicFooterGap = 6f;
        internal const int Columns = 3;
        internal const int TechRowsPerCol = 10;
        internal const int WindowSetSlots = 0;
        internal const int WindowRosterList = 1;
        internal const int WindowTechGrid = 4;
        internal const int WindowHpKeyTechs = 5;

        private const float CardPadX = 14f;
        private const float CardPadTop = 10f;
        private const float CardPadBottom = 10f;
        private const float ColGap = 10f;
        private const float ActionGap = 6f;
        private const float FooterSepHeight = 10f;
        private const float MinRowHeight = 22f;
        private const float MaxRowHeight = 30f;

        private static readonly string[] PositionNames = { "LF", "RF", "MF", "LD", "RD", "GL" };

        private readonly VisualElement _parent;
        private readonly VisualElement _card;
        private readonly Label _headerTitle, _headerMeta;
        private readonly VisualElement _gridWrap;
        private readonly MenuList _grid;
        private readonly FooterView _remasteredFooter;
        private readonly VisualElement _classicCard;
        private readonly FooterView _classicFooter;

        private readonly string[] _rowNames = new string[BlitzTechMenuState.GridChoiceCount];
        private readonly string[] _rowCosts = new string[BlitzTechMenuState.GridChoiceCount];
        private readonly BlitzTechCellInfo[] _cellInfos = new BlitzTechCellInfo[BlitzTechMenuState.GridChoiceCount];
        private readonly StringBuilder _sb = new StringBuilder(256);

        private MessageView.OnePick _pick;
        private Vector2 _panelSize;
        private Vector2 _lastLayoutSize;
        private BlitzTechRemasteredLayout _layout;
        private ulong _lastRenderKey;
        private int _lastCursor = int.MinValue;
        private int _lastScope = int.MinValue;
        private int _lastLang = -1;
        private int _lastOpenId = int.MinValue;
        private string _openKey = "";
        private bool _remasteredShown, _classicShown, _blocked, _window4Open, _lastClassic, _classicRectApplied;
        private Rect? _lastWindow4Box;
        private Rect _lastClassicPlacedRect;
        private BlitzState? _lastBlitz;
        private BlitzTechMenuState? _lastMenu;
        private Snapshot? _lastSnap;
        private UiText? _lastText;
        private MessageView? _lastMessages;

        private sealed class FooterView
        {
            internal readonly VisualElement Root;
            internal readonly Label HpValue, KeyLabel, KeyList, SetLabel, SetList;

            internal FooterView(VisualElement parent, string name)
            {
                Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
                Root.AddToClassList("blitz-tech-footer");
                parent.Add(Root);

                var topRow = new VisualElement { pickingMode = PickingMode.Ignore };
                topRow.AddToClassList("blitz-tech-footer-row");
                Root.Add(topRow);

                var hpWrap = new VisualElement { pickingMode = PickingMode.Ignore };
                hpWrap.AddToClassList("blitz-tech-hp-wrap");
                topRow.Add(hpWrap);
                var hpLbl = Ui.Label(hpWrap, "blitz-tech-footer-label", "Current HP");
                hpLbl.enableRichText = false;
                HpValue = Ui.Label(hpWrap, "blitz-tech-hp-value");
                HpValue.enableRichText = true;

                var keyWrap = new VisualElement { pickingMode = PickingMode.Ignore };
                keyWrap.AddToClassList("blitz-tech-keys-wrap");
                topRow.Add(keyWrap);
                KeyLabel = Ui.Label(keyWrap, "blitz-tech-key-label", "Key Techniques:");
                KeyLabel.enableRichText = false;
                KeyList = Ui.Label(keyWrap, "blitz-tech-key-list");
                KeyList.enableRichText = true;

                var setRow = new VisualElement { pickingMode = PickingMode.Ignore };
                setRow.AddToClassList("blitz-tech-footer-row");
                setRow.AddToClassList("blitz-tech-set-row");
                Root.Add(setRow);
                SetLabel = Ui.Label(setRow, "blitz-tech-footer-label", "Set Techs:");
                SetLabel.enableRichText = false;
                SetList = Ui.Label(setRow, "blitz-tech-set-list");
                SetList.enableRichText = true;
            }
        }

        internal BlitzTechMenu(VisualElement parent, Ui ui)
        {
            _parent = parent;

            _card = new VisualElement { name = "blitz-tech-menu", pickingMode = PickingMode.Position };
            _card.AddToClassList("blitz-card");
            _card.AddToClassList("blitz-tech-card");
            Ui.Show(_card, false);
            _parent.Add(_card);

            var header = new VisualElement { name = "blitz-tech-header", pickingMode = PickingMode.Ignore };
            header.AddToClassList("blitz-tech-header");
            _card.Add(header);
            _headerTitle = Ui.Label(header, "blitz-tech-title");
            _headerTitle.enableRichText = true;
            _headerMeta = Ui.Label(header, "blitz-tech-meta");
            _headerMeta.enableRichText = true;

            _gridWrap = new VisualElement { name = "blitz-tech-grid-wrap", pickingMode = PickingMode.Ignore };
            _gridWrap.AddToClassList("blitz-tech-grid-wrap");
            _card.Add(_gridWrap);

            _grid = ui.Menu(_gridWrap, "blitz-tech-grid");
            _grid.RichText = true;
            _grid.HoverSelects = true;
            _grid.RingWrap = true;
            _grid.Total = BlitzTechMenuState.GridChoiceCount;
            _grid.GameMenuOpen = () => _remasteredShown && !_blocked && _window4Open && _pick.Armed(_grid.Confirms);

            var sep = new VisualElement { pickingMode = PickingMode.Ignore };
            sep.AddToClassList("blitz-card-sep");
            sep.AddToClassList("blitz-tech-sep");
            _card.Add(sep);

            _remasteredFooter = new FooterView(_card, "blitz-tech-footer");

            _classicCard = new VisualElement { name = "blitz-tech-classic-footer", pickingMode = PickingMode.Ignore };
            _classicCard.AddToClassList("blitz-card");
            _classicCard.AddToClassList("blitz-card-classic");
            _classicCard.AddToClassList("blitz-tech-classic-card");
            Ui.Show(_classicCard, false);
            _parent.Add(_classicCard);
            _classicFooter = new FooterView(_classicCard, "blitz-tech-classic-footer-inner");

            _parent.RegisterCallback<GeometryChangedEvent>(e => Place(e.newRect.size));
            _classicCard.RegisterCallback<GeometryChangedEvent>(e =>
            {
                if (_classicShown
                    && (Mathf.Abs(e.newRect.width - e.oldRect.width) > 0.5f || Mathf.Abs(e.newRect.height - e.oldRect.height) > 0.5f))
                    PlaceClassicFooter();
            });
        }

        // Inspection helpers for EditMode tests and self-tests
        internal bool RemasteredShown => _remasteredShown;
        internal bool ClassicFooterShown => _classicShown;
        internal VisualElement CardElement => _card;
        internal VisualElement ClassicFooterElement => _classicCard;
        internal Rect CardBox => _card.worldBound;
        internal Rect ClassicFooterBox => _classicCard.worldBound;
        internal string HeaderText => MessageView.Clean(_headerTitle.text) + " | " + MessageView.Clean(_headerMeta.text);
        internal string FooterText
        {
            get
            {
                var f = _classicShown ? _classicFooter : _remasteredFooter;
                return "HP " + MessageView.Clean(f.HpValue.text)
                    + " | Key: " + MessageView.Clean(f.KeyList.text)
                    + " | Set: " + MessageView.Clean(f.SetList.text);
            }
        }
        internal int GridCursor => _grid.Cursor;
        internal int GridShownRows => _grid.ShownRows;
        internal VisualElement? GridRowElement(int index) => _grid.RowElement(index);
        internal bool GridWraps => _grid.RingWrap;
        internal int GridTotal => _grid.Total;
        internal Rect? Window4RectForTest { get; set; }

        internal static BlitzTechCellInfo ClassifyCell(BlitzTechMenuState state, int cellIndex)
        {
            if (cellIndex == BlitzTechMenuState.DropTechRow || cellIndex == BlitzTechMenuState.PageToggleRow)
                return new BlitzTechCellInfo(0, BlitzTechCellKind.Action, 0, false, false, -1);
            int techId = state.TechIdForCell(cellIndex);
            if (techId <= 0)
                return new BlitzTechCellInfo(0, BlitzTechCellKind.Empty, 0, false, false, -1);
            bool key = state.IsKeyTech(techId);
            int eqSlot = state.EquippedSlotOf(techId);
            if (eqSlot >= 0)
            {
                short cost = state.CostOf(techId);
                return new BlitzTechCellInfo(techId, BlitzTechCellKind.LearnedSet, cost, key, false, eqSlot);
            }
            if (state.IsLearned(techId))
            {
                short cost = state.CostOf(techId);
                bool overHp = state.ExceedsHpToEquip(techId);
                return new BlitzTechCellInfo(techId, BlitzTechCellKind.LearnedAvailable, cost, key, overHp, -1);
            }
            if (state.IsUncovered(techId))
                return new BlitzTechCellInfo(techId, BlitzTechCellKind.Unlearned, 0, key, false, -1);
            return new BlitzTechCellInfo(techId, BlitzTechCellKind.Empty, 0, key, false, -1);
        }

        internal static bool IsTechGridWindowOpen(BlitzState? blitz)
        {
            if (blitz == null || !blitz.SetUp) return false;
            int m = blitz.MessageIn(WindowTechGrid);
            return m == BlitzCards.TechGridMessage || m == BlitzCards.TechGridNextMessage;
        }

        /// <summary>
        /// Bitmask of <see cref="MessageView"/> windows to hide while the Set Techs grid is open:
        /// Remastered hides windows 0 (bare set slots), 1 (background Set Techs roster list that would bleed
        /// behind the card while already named in the header), 4 (raw 3-col grid), and 5 (bare HP/Key Techs),
        /// while keeping window 3 (hovered tech description) cleanly visible above the card;
        /// Classic keeps windows 1 and 4 and hides only colliding bare windows 0 and 5.
        /// </summary>
        internal static uint HiddenMessageMask(BlitzState? blitz, BlitzTechMenuState? menu, bool classic, bool blocked)
        {
            if (blocked || !IsTechGridWindowOpen(blitz) || menu == null || !menu.GridOpen) return 0u;
            return classic
                ? (1u << WindowSetSlots) | (1u << WindowHpKeyTechs)
                : (1u << WindowSetSlots) | (1u << WindowRosterList) | (1u << WindowTechGrid) | (1u << WindowHpKeyTechs);
        }

        internal static bool HasActiveWindow4(Snapshot? snap)
        {
            if (snap == null) return false;
            for (int i = 0; i < snap.Messages.Count; i++)
            {
                var m = snap.Messages[i];
                if (m.Window == WindowTechGrid && (m.State == 1 || m.State == 2)) return true;
            }
            return false;
        }

        internal static uint HiddenMessageMask(BlitzState? blitz, BlitzTechMenuState? menu, Snapshot? snap, bool classic, bool blocked)
        {
            if (snap != null && (snap.World.Battle || !MessageView.IsBlitzEvent(snap.World.Event) || !HasActiveWindow4(snap)))
                return 0u;
            return HiddenMessageMask(blitz, menu, classic, blocked);
        }

        internal static BlitzTechRemasteredLayout ComputeRemasteredLayout(Vector2 panelSize)
        {
            if (!(panelSize.x > 0f) || !(panelSize.y > 0f))
                return new BlitzTechRemasteredLayout(default, 0f, 0f, 0f, 0f, 0f, Array.Empty<Rect>());

            var frame = MessageView.DesignFrame(panelSize);
            float maxCardW = Mathf.Max(0f, panelSize.x - 2f * ViewportInset);
            float cardW = Mathf.Min(frame.width * 0.91f, maxCardW);
            float cardX = Mathf.Clamp(frame.x + (frame.width - cardW) * 0.5f,
                ViewportInset, Mathf.Max(ViewportInset, panelSize.x - ViewportInset - cardW));

            // Starts cleanly below Window 3 (tech description at y = 7%..26% of the 16:9 frame)
            float minTop = frame.y + frame.height * 0.275f;
            float maxBottom = panelSize.y - ViewportInset;
            float availH = Mathf.Max(0f, maxBottom - minTop);

            float headerH = Mathf.Clamp(Mathf.Round(frame.height * 0.042f), 26f, 34f);
            float footerH = Mathf.Clamp(Mathf.Round(frame.height * 0.068f), 48f, 62f);
            float chromeH = CardPadTop + CardPadBottom + headerH + 6f + FooterSepHeight + footerH;
            float availGridH = Mathf.Max(0f, availH - chromeH);
            float rowH = Mathf.Clamp(Mathf.Floor((availGridH - ActionGap) / (TechRowsPerCol + 1)), MinRowHeight, MaxRowHeight);
            float gridH = TechRowsPerCol * rowH + ActionGap + rowH;
            float cardH = Mathf.Min(availH, chromeH + gridH);

            // If tight (e.g. small scaled viewport), shrink footer slightly before letting grid overflow
            if (chromeH + gridH > availH)
            {
                float excess = (chromeH + gridH) - availH;
                footerH = Mathf.Max(52f, footerH - excess);
                float remainGrid = Mathf.Max(0f, availH - (CardPadTop + CardPadBottom + headerH + 6f + FooterSepHeight + footerH));
                rowH = Mathf.Clamp(Mathf.Floor((remainGrid - ActionGap) / (TechRowsPerCol + 1)), 20f, MaxRowHeight);
                gridH = TechRowsPerCol * rowH + ActionGap + rowH;
                cardH = Mathf.Min(availH, CardPadTop + CardPadBottom + headerH + 6f + FooterSepHeight + footerH + gridH);
            }

            float cardY = Mathf.Clamp(minTop, ViewportInset, Mathf.Max(ViewportInset, panelSize.y - ViewportInset - cardH));
            var cardRect = new Rect(cardX, cardY, cardW, cardH);

            float gridW = Mathf.Max(0f, cardW - 2f * CardPadX);
            float colW = Mathf.Floor((gridW - (Columns - 1) * ColGap) / Columns);
            var cells = new Rect[BlitzTechMenuState.GridChoiceCount];
            for (int i = 0; i < BlitzTechMenuState.PageSize; i++)
            {
                int col = i / TechRowsPerCol;
                int row = i % TechRowsPerCol;
                float x = col * (colW + ColGap);
                float y = row * rowH;
                cells[i] = new Rect(x, y, colW, rowH);
            }
            float actionY = TechRowsPerCol * rowH + ActionGap;
            // Index 30: Drop Tech (column 1), Index 31: Next/Previous Page (column 2)
            cells[BlitzTechMenuState.DropTechRow] = new Rect(1 * (colW + ColGap), actionY, colW, rowH);
            cells[BlitzTechMenuState.PageToggleRow] = new Rect(2 * (colW + ColGap), actionY, colW, rowH);

            return new BlitzTechRemasteredLayout(cardRect, headerH, gridW, gridH, rowH, footerH, cells);
        }

        internal static Rect ComputeClassicFooterRect(Vector2 panelSize, Rect? window4Box, Vector2 footerSize)
        {
            if (!(panelSize.x > 0f) || !(panelSize.y > 0f)) return default;
            var frame = MessageView.DesignFrame(panelSize);
            float maxW = Mathf.Max(0f, panelSize.x - 2f * ViewportInset);
            float maxH = Mathf.Max(0f, panelSize.y - 2f * ViewportInset);
            float wantW = window4Box.HasValue && window4Box.Value.width > 1f
                ? window4Box.Value.width
                : (footerSize.x > 1f ? footerSize.x : frame.width * 0.91f);
            float w = Mathf.Min(wantW, maxW);
            float h = Mathf.Min(footerSize.y > 1f ? footerSize.y : 72f, maxH);

            float x = window4Box.HasValue && window4Box.Value.width > 1f
                ? window4Box.Value.x + (window4Box.Value.width - w) * 0.5f
                : frame.x + (frame.width - w) * 0.5f;
            x = Mathf.Clamp(x, ViewportInset, Mathf.Max(ViewportInset, panelSize.x - ViewportInset - w));

            float anchorBottom = window4Box.HasValue && window4Box.Value.height > 1f
                ? window4Box.Value.yMax
                : frame.y + frame.height * 0.79f;
            float y = anchorBottom + ClassicFooterGap;
            float maxY = Mathf.Max(ViewportInset, panelSize.y - ViewportInset - h);
            if (y > maxY) y = maxY;
            y = Mathf.Clamp(y, ViewportInset, maxY);
            return new Rect(x, y, w, h);
        }

        internal void Place(Vector2 size)
        {
            if (!(size.x > 0f) || !(size.y > 0f)) return;
            _panelSize = size;
            _classicRectApplied = false;
            ApplyRemasteredLayout();
            PlaceClassicFooter();
        }

        private void ApplyRemasteredLayout()
        {
            if (!(_panelSize.x > 0f) || !(_panelSize.y > 0f)) return;
            if (Mathf.Abs(_panelSize.x - _lastLayoutSize.x) < 0.5f
                && Mathf.Abs(_panelSize.y - _lastLayoutSize.y) < 0.5f
                && _layout.Cells != null && _layout.Cells.Length == BlitzTechMenuState.GridChoiceCount)
                return;

            _lastLayoutSize = _panelSize;
            _layout = ComputeRemasteredLayout(_panelSize);
            _card.style.left = _layout.CardRect.x;
            _card.style.top = _layout.CardRect.y;
            _card.style.width = _layout.CardRect.width;
            _card.style.maxWidth = _layout.CardRect.width;
            _card.style.height = StyleKeyword.Auto;
            _card.style.maxHeight = Mathf.Max(0f, _panelSize.y - ViewportInset - _layout.CardRect.y);
            _grid.SetCells(_layout.Cells);
        }

        private bool TryResolveWindow4(MessageView? messages, out Rect rect)
        {
            if (Window4RectForTest.HasValue)
            {
                rect = Window4RectForTest.Value;
                return rect.width > 1f && rect.height > 1f;
            }
            if (messages != null && messages.TryWindowRect(WindowTechGrid, out rect)) return true;
            rect = default;
            return false;
        }

        private void PlaceClassicFooter()
        {
            if (!(_panelSize.x > 0f) || !(_panelSize.y > 0f)) return;
            var frame = MessageView.DesignFrame(_panelSize);
            float maxW = Mathf.Max(0f, _panelSize.x - 2f * ViewportInset);
            float baseW = _lastWindow4Box.HasValue && _lastWindow4Box.Value.width > 1f
                ? _lastWindow4Box.Value.width
                : frame.width * 0.91f;
            float wantW = Mathf.Min(baseW, maxW);
            var cur = _classicCard.layout.size;
            var size = new Vector2(wantW, !float.IsNaN(cur.y) && cur.y > 1f ? cur.y : 58f);
            var r = ComputeClassicFooterRect(_panelSize, _lastWindow4Box, size);
            if (_classicRectApplied
                && Mathf.Abs(r.x - _lastClassicPlacedRect.x) < 0.5f
                && Mathf.Abs(r.y - _lastClassicPlacedRect.y) < 0.5f
                && Mathf.Abs(wantW - _lastClassicPlacedRect.width) < 0.5f)
                return;
            _lastClassicPlacedRect = new Rect(r.x, r.y, wantW, r.height);
            _classicRectApplied = true;
            _classicCard.style.width = wantW;
            _classicCard.style.maxWidth = wantW;
            _classicCard.style.left = r.x;
            _classicCard.style.top = r.y;
        }

        private void SyncClassicWindow4Anchor()
        {
            bool hasW4 = TryResolveWindow4(_lastMessages, out var w4Rect);
            if (hasW4 == _lastWindow4Box.HasValue
                && (!hasW4 || (Mathf.Abs(w4Rect.x - _lastWindow4Box!.Value.x) < 0.5f
                    && Mathf.Abs(w4Rect.y - _lastWindow4Box.Value.y) < 0.5f
                    && Mathf.Abs(w4Rect.width - _lastWindow4Box.Value.width) < 0.5f
                    && Mathf.Abs(w4Rect.height - _lastWindow4Box.Value.height) < 0.5f)))
                return;
            _lastWindow4Box = hasW4 ? (Rect?)w4Rect : null;
            PlaceClassicFooter();
        }

        internal void Hide()
        {
            if (_remasteredShown)
            {
                _remasteredShown = false;
                Ui.Show(_card, false);
                _grid.ClearIntent();
            }
            if (_classicShown)
            {
                _classicShown = false;
                Ui.Show(_classicCard, false);
            }
            _window4Open = false;
            _classicRectApplied = false;
            _lastWindow4Box = null;
            _pick.Reset(_grid.Confirms);
            _lastRenderKey = 0;
            _lastCursor = int.MinValue;
            _lastScope = int.MinValue;
            _lastSnap = null;
        }

        internal void Cover(bool blocked)
        {
            bool wasBlocked = _blocked;
            _blocked = blocked;
            if (blocked)
            {
                if (_remasteredShown) { _remasteredShown = false; Ui.Show(_card, false); _grid.ClearIntent(); }
                if (_classicShown) { _classicShown = false; Ui.Show(_classicCard, false); }
                return;
            }
            bool classic = Looks.LiveLook.Classic;
            if ((wasBlocked || classic != _lastClassic) && _lastBlitz != null && _lastMenu != null && _lastSnap != null)
                RenderCore(_lastBlitz, _lastMenu, _lastSnap, _lastText, _lastMessages, false, allowNoGame: _lastText == null);
            else if (_classicShown)
                SyncClassicWindow4Anchor();
        }

        internal void RenderForTest(BlitzState blitz, BlitzTechMenuState menu, Snapshot s, bool blocked) =>
            RenderCore(blitz, menu, s, null, null, blocked, allowNoGame: true);

        internal void Render(BlitzState blitz, BlitzTechMenuState menu, Snapshot s, UiText text, MessageView? messages, bool blocked) =>
            RenderCore(blitz, menu, s, text, messages, blocked, allowNoGame: false);

        private void RenderCore(BlitzState blitz, BlitzTechMenuState menu, Snapshot s, UiText? text, MessageView? messages, bool blocked, bool allowNoGame)
        {
            _blocked = blocked;
            _lastBlitz = blitz;
            _lastMenu = menu;
            _lastSnap = s;
            _lastText = text;
            _lastMessages = messages;
            bool classic = Looks.LiveLook.Classic;
            _lastClassic = classic;

            if (blocked)
            {
                if (_remasteredShown) { _remasteredShown = false; Ui.Show(_card, false); _grid.ClearIntent(); }
                if (_classicShown) { _classicShown = false; Ui.Show(_classicCard, false); }
                return;
            }
            if (s.World.Battle || !MessageView.IsBlitzEvent(s.World.Event)
                || (!allowNoGame && text?.Game == null) || !IsTechGridWindowOpen(blitz) || !menu.GridOpen || !HasActiveWindow4(s))
            {
                Hide();
                return;
            }

            if (_panelSize == Vector2.zero) Place(_parent.layout.size);

            Message? win4 = null;
            foreach (var m in s.Messages)
            {
                if (m.Window == WindowTechGrid && m.State == 2) { win4 = m; break; }
            }
            _window4Open = win4 != null;
            int cursor = win4 != null && win4.Choice >= 0 && win4.Choice < BlitzTechMenuState.GridChoiceCount
                ? win4.Choice
                : (menu.Cursor >= 0 && menu.Cursor < BlitzTechMenuState.GridChoiceCount ? menu.Cursor : 0);

            int openId = (menu.Slot << 8) | (menu.EditSlot << 1) | (menu.IsPage2 ? 1 : 0);
            if (openId != _lastOpenId)
            {
                _lastOpenId = openId;
                _openKey = menu.Slot.ToString(CultureInfo.InvariantCulture) + ":"
                    + menu.EditSlot.ToString(CultureInfo.InvariantCulture) + ":"
                    + (menu.IsPage2 ? "2" : "1");
            }
            _pick.Track(win4 != null ? win4.State : 0, _openKey, s.Update, _grid.Confirms);

            int lang = s.World.Language;
            ulong renderKey = menu.ContentSignature ^ ((ulong)(uint)lang * 0x9e3779b97f4a7c15UL);
            bool contentChanged = renderKey != _lastRenderKey || lang != _lastLang;

            if (classic)
            {
                if (_remasteredShown)
                {
                    _remasteredShown = false;
                    Ui.Show(_card, false);
                    _grid.ClearIntent();
                }
                if (contentChanged || !_classicShown)
                {
                    PopulateFooter(_classicFooter, menu, text);
                    _lastRenderKey = renderKey;
                    _lastLang = lang;
                }
                _lastWindow4Box = TryResolveWindow4(messages, out var w4Rect) ? (Rect?)w4Rect : null;
                PlaceClassicFooter();
                if (!_classicShown)
                {
                    _classicShown = true;
                    Ui.Show(_classicCard, true);
                }
                return;
            }

            // Remastered mode
            if (_classicShown)
            {
                _classicShown = false;
                Ui.Show(_classicCard, false);
            }
            ApplyRemasteredLayout();

            int scope = (menu.Slot << 16) ^ (menu.EditSlot << 8) ^ (menu.IsPage2 ? 1 : 0) ^ (_pick.Opening << 20);
            if (contentChanged || !_remasteredShown || cursor != _lastCursor || scope != _lastScope)
            {
                if (contentChanged || !_remasteredShown)
                {
                    PopulateHeader(menu, text);
                    PopulateFooter(_remasteredFooter, menu, text);
                    BuildGridRows(menu, text);
                    _lastRenderKey = renderKey;
                    _lastLang = lang;
                }
                _lastCursor = cursor;
                _lastScope = scope;
                _grid.Present(_rowNames, cursor, scope, null, null, _rowCosts, null);
                ApplyCellClasses();
            }

            if (!_remasteredShown)
            {
                _remasteredShown = true;
                Ui.Show(_card, true);
            }
        }

        private void PopulateHeader(BlitzTechMenuState menu, UiText? text)
        {
            string pos = menu.Slot < PositionNames.Length ? PositionNames[menu.Slot] : "";
            string playerName = Name(text, FfxGame.BlitzPlayers, menu.Player);
            _sb.Clear();
            if (pos.Length > 0) _sb.Append("<color=#9fc3c8>").Append(pos).Append("</color>  ");
            _sb.Append(playerName);
            if (menu.SlotCount > 0 && menu.EditSlot < menu.SlotCount)
                _sb.Append("  <color=#b1dccc>·  Slot ").Append(menu.EditSlot + 1).Append('/').Append(menu.SlotCount).Append("</color>");
            Ui.Text(_headerTitle, _sb.ToString());

            _sb.Clear();
            _sb.Append("Page ").Append(menu.IsPage2 ? '2' : '1').Append(" / 2");
            _sb.Append("  <color=#9fc3c8>·</color>  ").Append(menu.LearnedCount()).Append(" learned");
            Ui.Text(_headerMeta, _sb.ToString());
        }

        private void PopulateFooter(FooterView view, BlitzTechMenuState menu, UiText? text)
        {
            _sb.Clear();
            _sb.Append(menu.CurrentHp.ToString(CultureInfo.InvariantCulture));
            if (menu.BaseHp > 0 && menu.BaseHp != menu.CurrentHp)
                _sb.Append(" <size=80%><color=#9fc3c8>(base ").Append(menu.BaseHp.ToString(CultureInfo.InvariantCulture)).Append(")</color></size>");
            Ui.Text(view.HpValue, _sb.ToString());

            _sb.Clear();
            int keyShown = 0;
            for (int i = 0; i < BlitzTechMenuState.KeyTechCount; i++)
            {
                byte id = menu.KeyTechs[i];
                if (id == 0) continue;
                if (keyShown++ > 0) _sb.Append("  <color=#567982>·</color>  ");
                string kName = Name(text, FfxGame.BlitzTechs, id);
                bool learned = menu.IsLearned(id) || menu.IsEquipped(id);
                if (learned)
                    _sb.Append("<color=#9cf6fb>").Append(kName).Append("</color>");
                else
                    _sb.Append("<color=#c8d6df>").Append(kName).Append("</color>");
            }
            if (keyShown == 0) _sb.Append("<color=#7d919a>None</color>");
            Ui.Text(view.KeyList, _sb.ToString());

            _sb.Clear();
            int slots = Math.Min((int)menu.SlotCount, BlitzTechMenuState.MaxEquipped);
            if (slots == 0)
            {
                _sb.Append("<color=#7d919a>No tech slots</color>");
            }
            else
            {
                for (int i = 0; i < slots; i++)
                {
                    if (i > 0) _sb.Append("   ");
                    bool editing = i == menu.EditSlot;
                    byte id = menu.Equipped[i];
                    if (editing) _sb.Append("<color=#ffe085>[");
                    else _sb.Append("<color=#8ba9b2>");
                    _sb.Append(i + 1).Append(editing ? "] " : " ");
                    _sb.Append("</color>");
                    if (id > 0)
                    {
                        string tName = Name(text, FfxGame.BlitzTechs, id);
                        short cost = menu.CostOf(id);
                        _sb.Append(editing ? "<color=#fff0c2>" : "<color=#e6eef5>").Append(tName).Append("</color>");
                        if (cost > 0)
                            _sb.Append(" <color=#ffe085>").Append(cost.ToString(CultureInfo.InvariantCulture)).Append(" HP</color>");
                    }
                    else
                    {
                        _sb.Append(editing ? "<color=#ffe085>Empty</color>" : "<color=#7d919a>—</color>");
                    }
                }
            }
            Ui.Text(view.SetList, _sb.ToString());
        }

        private void BuildGridRows(BlitzTechMenuState menu, UiText? text)
        {
            for (int i = 0; i < BlitzTechMenuState.GridChoiceCount; i++)
            {
                var info = ClassifyCell(menu, i);
                _cellInfos[i] = info;
                switch (info.Kind)
                {
                    case BlitzTechCellKind.LearnedAvailable:
                    {
                        string tName = Name(text, FfxGame.BlitzTechs, info.TechId);
                        _rowNames[i] = info.IsKey ? "<color=#9cf6fb>" + tName + "</color>" : tName;
                        string costStr = info.Cost > 0 ? info.Cost.ToString(CultureInfo.InvariantCulture) + " HP" : "0 HP";
                        _rowCosts[i] = info.OverHp ? "<color=#ff7777>" + costStr + "</color>" : costStr;
                        break;
                    }
                    case BlitzTechCellKind.LearnedSet:
                    {
                        string tName = Name(text, FfxGame.BlitzTechs, info.TechId);
                        _rowNames[i] = tName;
                        string costStr = info.Cost > 0 ? info.Cost.ToString(CultureInfo.InvariantCulture) + " HP" : "";
                        _rowCosts[i] = costStr.Length > 0 ? "SET · " + costStr : "SET";
                        break;
                    }
                    case BlitzTechCellKind.Unlearned:
                        _rowNames[i] = "--------";
                        _rowCosts[i] = "";
                        break;
                    case BlitzTechCellKind.Empty:
                        _rowNames[i] = "·";
                        _rowCosts[i] = "";
                        break;
                    case BlitzTechCellKind.Action:
                        if (i == BlitzTechMenuState.DropTechRow)
                        {
                            _rowNames[i] = "Drop Tech";
                            _rowCosts[i] = "Clear slot";
                        }
                        else
                        {
                            _rowNames[i] = menu.IsPage2 ? "Previous Page" : "Next Page";
                            _rowCosts[i] = menu.IsPage2 ? "‹ Page 1" : "Page 2 ›";
                        }
                        break;
                }
            }
        }

        private void ApplyCellClasses()
        {
            for (int i = 0; i < BlitzTechMenuState.GridChoiceCount; i++)
            {
                var row = _grid.RowElement(i);
                if (row == null) continue;
                var info = _cellInfos[i];
                row.AddToClassList("blitz-tech-cell");
                row.EnableInClassList("blitz-tech-cell-avail", info.Kind == BlitzTechCellKind.LearnedAvailable);
                row.EnableInClassList("blitz-tech-cell-set", info.Kind == BlitzTechCellKind.LearnedSet);
                row.EnableInClassList("blitz-tech-cell-unlearned", info.Kind == BlitzTechCellKind.Unlearned);
                row.EnableInClassList("blitz-tech-cell-empty", info.Kind == BlitzTechCellKind.Empty);
                row.EnableInClassList("blitz-tech-cell-action", info.Kind == BlitzTechCellKind.Action);
                row.EnableInClassList("blitz-tech-cell-overhp", info.OverHp);
                row.EnableInClassList("blitz-tech-cell-key", info.IsKey);
                var cnt = _grid.RowCountElement(i);
                if (cnt != null) cnt.enableRichText = true;
            }
        }

        private static string Name(UiText? text, int dict, int entry)
        {
            if (entry == 0xff || entry < 0) return "—";
            var bytes = text?.Game?.BlitzName(dict, entry);
            if (bytes == null) return "#" + entry.ToString(CultureInfo.InvariantCulture);
            var name = MessageView.Clean(text!.Raw(bytes));
            return name.Length > 0 ? EscapeRich(name) : "#" + entry.ToString(CultureInfo.InvariantCulture);
        }

        private static string EscapeRich(string s) => s.IndexOf('<') < 0 ? s : s.Replace("<", "<noparse><</noparse>");
    }
}
