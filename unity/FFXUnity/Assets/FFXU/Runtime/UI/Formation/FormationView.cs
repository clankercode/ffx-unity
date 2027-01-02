#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Formation
{
    /// <summary>
    /// UI Toolkit view for FFX's Triangle-menu Formation page (lane B117).
    /// <para>
    /// Active three on top, reserve below; shows each member's name, HP/MP and S.Lv; marks the pending first pick
    /// and greys story-locked / absent members. Hover highlights via CSS only (never sends game inputs); clicking
    /// a member walks the game's cursor and confirms via <see cref="FormationDriver"/>.
    /// </para>
    /// </summary>
    internal sealed class FormationView
    {
        private const int MaxActiveSlots = 3;
        private const int MaxReserveSlots = FormationState.MaxRows;
        private const float StickDeadzone = 0.55f;
        private const byte TapMaskUp = 0x01;
        private const byte TapMaskDown = 0x02;
        private const byte TapMaskConfirm = 0x04;
        private const byte TapMaskCancel = 0x08;
        private const byte TapMaskNav = TapMaskUp | TapMaskDown | TapMaskConfirm;
        private const byte TapMaskAll = TapMaskNav | TapMaskCancel;

        private readonly VisualElement _layer, _panel, _activeSection, _reserveSection;
        private readonly Label _title, _countSummary, _prompt, _help, _hint;
        private readonly Button _backButton;
        private readonly RowSlot[] _activeSlots = new RowSlot[MaxActiveSlots];
        private readonly RowSlot[] _reserveSlots = new RowSlot[MaxReserveSlots];

        private readonly FormationState _state = new FormationState();
        private readonly FormationModel _model = new FormationModel();
        private readonly FormationDriver _driver = new FormationDriver();
        private readonly UiTextAdapter _textAdapter = new UiTextAdapter();
        private readonly byte[] _buffer = new byte[FormationState.WireBytes];
        private readonly PartyApEntry[] _apEntries = new PartyApEntry[FfxGame.PartyApCount];

        private bool _open;
        private bool _wasOpenLogged;
        private ulong _lastChangeKey;
        private bool _hasChangeKey;
        private GameHost? _lastHost;
        private byte _ownedTapMask;

        /// <summary>Main-thread cost hooks for self-checks (stopwatch ticks per Render / Pump call).</summary>
        internal static Action<long>? RenderCost;
        internal static Action<long>? PumpCost;

        internal bool Open => _open;
        /// <summary>A left press inside the open formation layer, including the margin, is this screen's.</summary>
        internal bool ClaimsPress(Vector2 screenPos) => GameInput.ClaimsOverlayPress(_open, _layer, screenPos);
        internal FormationState State => _state;
        internal FormationModel Model => _model;
        internal FormationDriver Driver => _driver;
        internal Rect PanelBounds => _panel.worldBound;
        internal bool ClassicClassActive => _layer.ClassListContains("formation-classic");
        internal Button BackButton => _backButton;

        internal FormationView(VisualElement root)
        {
            var safe = Ui.Safe(root);
            _layer = new VisualElement { name = "formation-layer", pickingMode = PickingMode.Position };
            _layer.AddToClassList("formation-layer");
            var sheet = Resources.Load<StyleSheet>("ffxu-formation");
            if (sheet != null) _layer.styleSheets.Add(sheet);
            safe.Add(_layer);

            // Prevent UI Toolkit's built-in navigation from colliding with FFX's direct keyboard/pad controls.
            _layer.RegisterCallback<NavigationMoveEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationSubmitEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);
            _layer.RegisterCallback<NavigationCancelEvent>(e => e.StopPropagation(), TrickleDown.TrickleDown);

            _panel = Ui.Panel(_layer, "formation-panel");
            _panel.pickingMode = PickingMode.Position;
            _panel.AddToClassList("formation-panel");
            // Consume wheel events over the panel so scrolling never picks, swaps, or leaks behind the page.
            _panel.RegisterCallback<WheelEvent>(e => e.StopPropagation());

            // ---- Header ----
            var header = new VisualElement { name = "formation-header" };
            header.AddToClassList("formation-header");
            _panel.Add(header);

            var titleGroup = new VisualElement();
            titleGroup.AddToClassList("formation-title-group");
            header.Add(titleGroup);
            _title = Ui.Label(titleGroup, "formation-title", "Formation");
            _countSummary = Ui.Label(titleGroup, "formation-count", "");

            _prompt = Ui.Label(header, "formation-prompt", "");

            // ---- Body (Active Party on top, Reserve below) ----
            var body = new VisualElement { name = "formation-body" };
            body.AddToClassList("formation-body");
            _panel.Add(body);

            _activeSection = BuildSection(body, "formation-active", "ACTIVE PARTY", false,
                _activeSlots, MaxActiveSlots, true);
            _reserveSection = BuildSection(body, "formation-reserve", "RESERVE", true,
                _reserveSlots, MaxReserveSlots, false);

            // ---- Footer ----
            var footer = new VisualElement { name = "formation-footer" };
            footer.AddToClassList("formation-footer");
            _panel.Add(footer);

            var footerText = new VisualElement();
            footerText.AddToClassList("formation-footer-text");
            footer.Add(footerText);
            _help = Ui.Label(footerText, "formation-help", "");
            _hint = Ui.Label(footerText, "formation-hint", "");

            _backButton = new Button(OnBackClick)
            {
                name = "formation-back-btn",
                text = "Back",
                focusable = false,
            };
            _backButton.AddToClassList("formation-back-btn");
            footer.Add(_backButton);

            SyncLook();
            Ui.Show(_layer, false);
        }

        private VisualElement BuildSection(
            VisualElement body,
            string name,
            string heading,
            bool isReserve,
            RowSlot[] slots,
            int count,
            bool showColumns)
        {
            var section = new VisualElement { name = name };
            section.AddToClassList("formation-section");
            if (isReserve) section.AddToClassList("formation-section-reserve");
            body.Add(section);

            var head = new VisualElement();
            head.AddToClassList("formation-section-head");
            section.Add(head);

            var title = Ui.Label(head, "formation-section-title", heading);
            if (isReserve) title.AddToClassList("formation-section-title-reserve");
            if (showColumns)
            {
                Ui.Label(head, "formation-col-hp", "HP");
                Ui.Label(head, "formation-col-mp", "MP");
                Ui.Label(head, "formation-col-slv", "S.Lv");
            }

            var list = new VisualElement { name = name + "-list" };
            list.AddToClassList("formation-list");
            section.Add(list);

            for (int i = 0; i < count; i++)
            {
                var slot = new RowSlot(list, isReserve ? "reserve-" + i : "active-" + i, isReserve);
                RegisterSlotPointer(slot);
                slots[i] = slot;
            }
            return section;
        }

        private void RegisterSlotPointer(RowSlot slot)
        {
            // Hover highlights via CSS :hover only (never sends game inputs).
            // Ignore double-clicks (clickCount > 1) so a rapid second click after a swap cannot bleed into 0x0e and re-grab.
            slot.Root.RegisterCallback<ClickEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.mouse && e.button == 0)
                {
                    if (e.clickCount <= 1) OnRowClick(slot.ModelRow);
                    e.StopPropagation();
                }
            });
            slot.Root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch && slot.TouchId < 0) slot.TouchId = e.pointerId;
            });
            slot.Root.RegisterCallback<PointerCancelEvent>(_ => slot.TouchId = -1);
            slot.Root.RegisterCallback<PointerLeaveEvent>(e =>
            {
                if (slot.TouchId == e.pointerId) slot.TouchId = -1;
            });
            slot.Root.RegisterCallback<PointerUpEvent>(e =>
            {
                if (slot.TouchId < 0 || e.pointerId != slot.TouchId) return;
                slot.TouchId = -1;
                OnRowClick(slot.ModelRow);
                e.StopPropagation();
            });
        }

        internal void SyncLook() => _layer.EnableInClassList("formation-classic", Looks.LiveLook.Classic);

        /// <summary>
        /// Reads native Formation state only while <paramref name="allowOpen"/> is true (field main menu up) and
        /// updates the view. Returns true while Formation is open (so <see cref="FieldMenuView"/> hides the main
        /// option list and disables its choices).
        /// </summary>
        internal bool Render(Snapshot s, FfxGame? game, UiText text, bool allowOpen)
        {
            if (!allowOpen && !_open) return false;
            if (RenderCost == null) return RenderCore(s, game, text, allowOpen);
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            bool open = RenderCore(s, game, text, allowOpen);
            RenderCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
            return open;
        }

        private bool RenderCore(Snapshot s, FfxGame? game, UiText text, bool allowOpen)
        {
            if (!allowOpen || game == null || s.World.MapLoading || s.World.MapChange || s.World.SceneLoading)
            {
                if (_open) Hide();
                return false;
            }

            int n = game.FormationState(_buffer);
            if (n <= 0 || !_state.Parse(_buffer, n) || !_state.Open || _state.RowCount <= 0)
            {
                if (_open) Hide();
                return false;
            }
            _driver.Observe(_state);

            bool classic = Looks.LiveLook.Classic;
            _layer.EnableInClassList("formation-classic", classic);
            PartyApEntry[]? ap = game.PartyApProgress(_apEntries) >= FfxGame.PartyApCount ? _apEntries : null;
            ulong key = FormationModel.ChangeKey(_state, s, classic, ap);
            if (_open && _hasChangeKey && key == _lastChangeKey)
                return true;

            _hasChangeKey = true;
            _lastChangeKey = key;
            _textAdapter.Bind(text, s);
            _model.Build(_state, s, _textAdapter, ap);
            if (!_model.Visible)
            {
                Hide();
                return false;
            }

            ApplyModel(log: true);
            return true;
        }

        /// <summary>EditMode / self-test staging hook: renders a pre-populated state without a live game.</summary>
        internal void RenderStagedForTest(FormationState state, Snapshot? snapshot, IFormationTextResolver text, bool classic, PartyApEntry[]? apEntries = null)
        {
            _layer.EnableInClassList("formation-classic", classic);
            _state.CopyFrom(state);
            _model.Build(_state, snapshot, text, apEntries);
            if (!_model.Visible)
            {
                _open = false;
                _hasChangeKey = false;
                Ui.Show(_layer, false);
                return;
            }
            ApplyModel(log: false);
        }

        /// <summary>Pumps planned mouse-click scan codes into the game (B29: only while open and not blocked).</summary>
        internal void Pump(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_open && !_driver.Busy && _ownedTapMask == 0) return;
            if (PumpCost == null) { PumpCore(host, s, blocked, now); return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            PumpCore(host, s, blocked, now);
            PumpCost(System.Diagnostics.Stopwatch.GetTimestamp() - began);
        }

        private void PumpCore(GameHost host, Snapshot s, bool blocked, double now)
        {
            if (!_open && !_driver.Busy && _ownedTapMask == 0) return;
            bool menuOpen = _open && s.Save.Valid && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange
                && !s.World.SceneLoading && !SaveLoadView.MachineShowsScreen(s.Menus.SaveState)
                && !s.Menus.EscMenu && (s.Menus.MainMask & 2u) != 0 && _state.Open;
            bool effectiveBlocked = blocked || host.Captured || RoomMap.MapView.Active || StateOverlay.FullOpen;
            bool playerActed = !effectiveBlocked && (_driver.Busy || _ownedTapMask != 0) && PlayerActedThisFrame();
            if (!menuOpen || effectiveBlocked)
                ClearOwnedTaps(host, TapMaskAll);
            else if (playerActed)
                ClearOwnedTaps(host, TapMaskNav);
            int scan = _driver.NextScan(_state, menuOpen, effectiveBlocked, playerActed, now, out bool quiet);
            if (scan != 0)
            {
                RecordOwnedTap(host, scan);
                host.TapUpdates(scan, 2, quiet);
            }
        }

        private void RecordOwnedTap(GameHost host, int scan)
        {
            _lastHost = host;
            if (scan == FormationDriver.ScanUp) _ownedTapMask |= TapMaskUp;
            else if (scan == FormationDriver.ScanDown) _ownedTapMask |= TapMaskDown;
            else if (scan == FormationDriver.ScanConfirm) _ownedTapMask |= TapMaskConfirm;
            else if (scan == FormationDriver.ScanCancel) _ownedTapMask |= TapMaskCancel;
        }

        private void ClearOwnedTaps(GameHost? host, byte clearMask)
        {
            byte toClear = (byte)(_ownedTapMask & clearMask);
            if (toClear == 0) return;
            _ownedTapMask = (byte)(_ownedTapMask & ~toClear);
            var h = host ?? _lastHost;
            if (h == null) return;
            if ((toClear & TapMaskUp) != 0) h.ClearTap(FormationDriver.ScanUp);
            if ((toClear & TapMaskDown) != 0) h.ClearTap(FormationDriver.ScanDown);
            if ((toClear & TapMaskConfirm) != 0) h.ClearTap(FormationDriver.ScanConfirm);
            if ((toClear & TapMaskCancel) != 0) h.ClearTap(FormationDriver.ScanCancel);
        }

        private void Hide()
        {
            _open = false;
            _hasChangeKey = false;
            _driver.Reset();
            ClearOwnedTaps(null, TapMaskAll);
            Ui.Show(_layer, false);
            if (_wasOpenLogged)
            {
                _wasOpenLogged = false;
                Debug.Log("ffx: formation: closed");
            }
        }

        private void ApplyModel(bool log)
        {
            _open = true;
            Ui.Show(_layer, true);

            if (log)
            {
                _wasOpenLogged = true;
                Debug.Log($"ffx: formation: {FormationModel.Describe(_state)}");
            }

            Ui.Text(_title, _model.Title);
            Ui.Text(_countSummary, _model.CountSummary);
            Ui.Text(_prompt, _model.Prompt);
            _prompt.EnableInClassList("formation-prompt-picking", _model.PendingPickRow >= 0);

            int activeCount = _model.ActiveCount;
            int total = _model.Rows.Count;
            Ui.Show(_activeSection, activeCount > 0);
            for (int i = 0; i < MaxActiveSlots; i++)
            {
                if (i < activeCount && i < total)
                    BindSlot(_activeSlots[i], _model.Rows[i], i + 1);
                else
                    HideSlot(_activeSlots[i]);
            }

            int reserveCount = total - activeCount;
            Ui.Show(_reserveSection, reserveCount > 0);
            for (int i = 0; i < MaxReserveSlots; i++)
            {
                int rowIndex = activeCount + i;
                if (i < reserveCount && rowIndex < total)
                    BindSlot(_reserveSlots[i], _model.Rows[rowIndex], 0);
                else
                    HideSlot(_reserveSlots[i]);
            }

            Ui.Text(_help, _model.HelpLine);
            Ui.Hint(_hint, _model.Hint);
            if (_backButton.text != _model.BackLabel) _backButton.text = _model.BackLabel;
        }

        private static void BindSlot(RowSlot slot, FormationRow row, int activeOrdinal)
        {
            slot.ModelRow = row.RowIndex;
            Ui.Show(slot.Root, true);
            slot.Root.EnableInClassList("formation-row-selected", row.IsCursor);
            slot.Root.EnableInClassList("formation-row-picked", row.IsPicked);
            slot.Root.EnableInClassList("formation-row-locked", row.IsLocked);
            slot.Root.EnableInClassList("formation-row-weak", row.IsWeak);

            string mark = row.IsCursor ? "▸" : (row.IsPicked ? "↕" : "");
            Ui.Text(slot.Mark, mark);
            Ui.Text(slot.SlotTag, activeOrdinal > 0 ? activeOrdinal.ToString() : "R");
            Ui.Text(slot.Name, row.Name);

            if (row.IsPicked)
            {
                Ui.Show(slot.Badge, true);
                Ui.Text(slot.Badge, "SWAP");
                slot.Badge.EnableInClassList("formation-badge-picked", true);
                slot.Badge.EnableInClassList("formation-badge-locked", false);
            }
            else if (row.LockReason == FormationLockReason.StoryFixed)
            {
                Ui.Show(slot.Badge, true);
                Ui.Text(slot.Badge, "LOCKED");
                slot.Badge.EnableInClassList("formation-badge-picked", false);
                slot.Badge.EnableInClassList("formation-badge-locked", true);
            }
            else if (row.LockReason == FormationLockReason.Absent)
            {
                Ui.Show(slot.Badge, true);
                Ui.Text(slot.Badge, "ABSENT");
                slot.Badge.EnableInClassList("formation-badge-picked", false);
                slot.Badge.EnableInClassList("formation-badge-locked", true);
            }
            else
            {
                Ui.Show(slot.Badge, false);
            }

            Ui.Text(slot.Hp, $"{row.Hp}/{row.MaxHp}");
            PartyBars.ApplyFill(slot.HpFill, PartyBars.VitalFill(row.Hp, row.MaxHp));
            PartyBars.ApplyHpClasses(slot.HpCell, PartyBars.ClassifyHp(row.Hp, row.MaxHp));

            Ui.Text(slot.Mp, $"{row.Mp}/{row.MaxMp}");
            PartyBars.ApplyFill(slot.MpFill, PartyBars.VitalFill(row.Mp, row.MaxMp));

            Ui.Text(slot.Slv, row.SphereLevels.ToString());
            bool isAeon = row.CharacterId >= FfxGame.PartyApCount;
            if (slot.SlvFill.parent != null) Ui.Show(slot.SlvFill.parent, !isAeon);
            PartyBars.ApplyFill(slot.SlvFill, PartyBars.SlvProgress(row.SphereLevels, row.ApTowardNext, row.NextSlvTotalAp, isAeon));
            slot.SlvCell.EnableInClassList(PartyBars.SlvMaxClass, !isAeon && row.SphereLevels >= PartyBars.MaxSphereLevels);
        }

        private static void HideSlot(RowSlot slot)
        {
            slot.ModelRow = -1;
            slot.TouchId = -1;
            Ui.Show(slot.Root, false);
        }

        private void OnRowClick(int modelRow)
        {
            if (!_open || modelRow < 0) return;
            _driver.ClickRow(modelRow, _state, Time.realtimeSinceStartupAsDouble);
        }

        private void OnBackClick()
        {
            if (!_open) return;
            _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);
        }

        private static bool PlayerActedThisFrame()
        {
            if (PcMenuRouting.MouseBack) return true;
            var kb = FfxuKeys.ScreenKeyboard();
            if (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame
                || kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame
                || kb.wKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame
                || kb.sKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame
                || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.cKey.wasPressedThisFrame || kb.xKey.wasPressedThisFrame
                || kb.escapeKey.wasPressedThisFrame))
                return true;
            var pad = FfxuKeys.ScreenPad();
            if (pad != null && (pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame
                || pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame
                || pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
                || pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame
                || pad.leftStick.ReadValue().sqrMagnitude > StickDeadzone * StickDeadzone))
                return true;
            return false;
        }

        // ---- Self-test / EditMode helpers ----
        internal int VisibleRowCount => _model.Rows.Count;

        internal VisualElement? RowElementForTest(int modelRow)
        {
            for (int i = 0; i < MaxActiveSlots; i++)
                if (_activeSlots[i].ModelRow == modelRow) return _activeSlots[i].Root;
            for (int i = 0; i < MaxReserveSlots; i++)
                if (_reserveSlots[i].ModelRow == modelRow) return _reserveSlots[i].Root;
            return null;
        }

        internal Rect RowBoundForTest(int modelRow)
        {
            var el = RowElementForTest(modelRow);
            return el != null ? el.worldBound : default;
        }

        internal bool ClickRowForTest(int modelRow)
        {
            if (!_open || modelRow < 0) return false;
            return _driver.ClickRow(modelRow, _state, Time.realtimeSinceStartupAsDouble);
        }

        internal bool ClickBackForTest()
        {
            if (!_open) return false;
            return _driver.RequestCancel(_state, Time.realtimeSinceStartupAsDouble);
        }

        private sealed class RowSlot
        {
            internal readonly VisualElement Root;
            internal readonly VisualElement HpCell, HpFill, MpFill, SlvCell, SlvFill;
            internal readonly Label Mark, SlotTag, Name, Badge, Hp, Mp, Slv;
            internal int ModelRow = -1;
            internal int TouchId = -1;

            internal RowSlot(VisualElement parent, string name, bool isReserve)
            {
                Root = new VisualElement { name = "formation-" + name, pickingMode = PickingMode.Position };
                Root.AddToClassList("formation-row");
                if (!isReserve) Root.AddToClassList("formation-row-active");
                parent.Add(Root);

                Mark = Ui.Label(Root, "formation-mark", "");
                Mark.pickingMode = PickingMode.Ignore;
                SlotTag = Ui.Label(Root, "formation-slot-tag", isReserve ? "R" : "");
                if (isReserve) SlotTag.AddToClassList("formation-slot-tag-reserve");
                SlotTag.pickingMode = PickingMode.Ignore;
                Name = Ui.Label(Root, "formation-name", "");
                Name.pickingMode = PickingMode.Ignore;
                Badge = Ui.Label(Root, "formation-badge", "");
                Badge.pickingMode = PickingMode.Ignore;
                Ui.Show(Badge, false);

                (HpCell, Hp, HpFill) = PartyBars.MeteredCell(
                    Root, "formation-stat-cell", "formation-stat-hp",
                    "formation-bar", "formation-bar-fill", "formation-bar-hp");
                HpCell.AddToClassList("formation-stat-cell-hp");
                HpFill.name = "formation-" + name + "-hp-fill";

                VisualElement mpCell;
                (mpCell, Mp, MpFill) = PartyBars.MeteredCell(
                    Root, "formation-stat-cell", "formation-stat-mp",
                    "formation-bar", "formation-bar-fill", "formation-bar-mp");
                mpCell.AddToClassList("formation-stat-cell-mp");
                MpFill.name = "formation-" + name + "-mp-fill";

                (SlvCell, Slv, SlvFill) = PartyBars.MeteredCell(
                    Root, "formation-stat-cell", "formation-stat-slv",
                    "formation-bar", "formation-bar-fill", "formation-bar-slv");
                SlvCell.AddToClassList("formation-stat-cell-slv");
                SlvFill.name = "formation-" + name + "-slv-fill";

                Ui.Show(Root, false);
            }
        }

        private sealed class UiTextAdapter : IFormationTextResolver
        {
            private UiText? _text;
            private Snapshot? _snapshot;
            private byte[] _scratch = Array.Empty<byte>();

            internal void Bind(UiText text, Snapshot snapshot)
            {
                _text = text;
                _snapshot = snapshot;
            }

            public string Member(int index) =>
                _text != null && _snapshot != null ? _text.Member(_snapshot, index) : $"#{index}";

            public string Raw(byte[] bytes, int length)
            {
                if (_text == null || bytes == null || length <= 0) return "";
                if (length == bytes.Length) return _text.Raw(bytes);
                if (_scratch.Length != length) _scratch = new byte[length];
                Buffer.BlockCopy(bytes, 0, _scratch, 0, length);
                return _text.Raw(_scratch);
            }
        }
    }
}
