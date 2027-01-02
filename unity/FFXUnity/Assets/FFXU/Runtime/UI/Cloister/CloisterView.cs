#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Cloister
{
    /// <summary>
    /// Lane B33 (cloister-skip): non-pausing offer panel ("Cloister of Trials") and
    /// compact progress/result banner. Reuses <see cref="CutsceneSkip"/>'s speed and
    /// plain-message confirm rules; does not pause or capture movement input.
    /// </summary>
    internal sealed class CloisterView
    {
        /// <summary>Lane B453: the window's key help as key badges, built once.</summary>
        private static readonly KeyHint[] Hints =
        {
            new KeyHint(KeyBadgeRow.UpDown, "Select"), new KeyHint(KeyBadgeRow.Enter, "Confirm"), new KeyHint(KeyBadgeRow.Esc, "Dismiss"),
        };
        private const int ArrowUpScan = 0xc8, ArrowDownScan = 0xd0, EnterScan = 0x1c, ConfirmKeyScan = 0x2e, SpaceScan = 0x39;

        private readonly VisualElement _panel;
        private readonly MenuList _choices;
        private readonly Label _reasonLabel;
        private readonly Label _statusNotice;
        private readonly bool[] _greyed = new bool[3];
        private readonly byte[] _wire = new byte[CloisterState.WireBytes];
        private readonly CloisterOfferState _offer = new();
        private readonly Action<int, bool> _onRowSelect;
        private readonly Action<int, int> _tapConfirm;
        /// <summary>Lane B332: the skip's hold on the host's auto-input while it may send its Confirm.</summary>
        private readonly AutoInputHold _input = new("the cloister skip");

        private CloisterState _state;
        private CutsceneSkip.PlainMessageConfirmer _confirmer;
        private GameHost? _host;
        private FfxGame? _game;
        private int _cursor;
        private bool _panelVisible;
        /// <summary>The frame the offer became visible. Confirm on that frame is the key that opened it (UI-12).</summary>
        private int _openedFrame = -1;
        private bool _greyedShown;
        private uint _presentedVisit;
        private bool _speedHeld;
        private double _savedSpeed = 1.0;
        /// <summary>Review of B443: a speed was picked by hand while the ×8 hold stood (<see cref="NoteHandSpeed"/>).</summary>
        private bool _handPicked;
        private double _startPendingUntil;
        private string? _prizeName;
        private double _noticeUntil;
        private bool _noticeVisible;
        private string _noticeText = "";

        internal bool OfferVisible => _panelVisible;

        /// <summary>True on the frame the offer opened, so that press cannot also confirm a row.</summary>
        internal static bool OfferConfirmBlocked(int frame, int openedFrame) => openedFrame >= 0 && frame == openedFrame;
        internal bool SkipActive => _state.Active;
        /// <summary>Lane B443: the cloister skip holds the game at its own speed (and gives the player's back itself).</summary>
        internal bool SpeedHeld => _speedHeld;
        /// <summary>
        /// Review of lane B443: a speed picked by hand while the skip holds ×8 (PauseView.NoteHandPickedSpeed): it
        /// stays when the skip ends, as the cutscene skip's does (B215).
        /// </summary>
        internal void NoteHandSpeed()
        {
            if (_speedHeld) _handPicked = true;
        }
        internal CloisterState State => _state;
        internal int Cursor => _cursor;
        internal bool Choice1Greyed => _greyed[0];
        internal string StatusText => _noticeVisible ? _noticeText : "";
        internal string LastResult { get; private set; } = "";
        /// <summary>Confirm taps the skip has sent this run (the checks' log lines).</summary>
        internal int Taps { get; private set; }
        internal string? PrizeName => _prizeName;

        internal CloisterView(VisualElement root, Ui ui)
        {
            _onRowSelect = OnRowSelect;
            _tapConfirm = (scan, updates) => { Taps++; _host?.TapUpdates(scan, updates); };

            _panel = Ui.Panel(Ui.Safe(root), "cloister-offer", 560); // lane B11
            Ui.Center(_panel);
            _panel.style.top = 28;
            _panel.pickingMode = PickingMode.Position;
            Ui.Label(_panel, "ui-title", CloisterRules.PanelTitle);

            _choices = ui.Menu(_panel, "cloister-choices");
            _choices.Present(CloisterRules.Choices, 0, 1, null, _onRowSelect, null, _greyed);

            _reasonLabel = Ui.Label(_panel, "ui-copy");
            _reasonLabel.style.fontSize = 15;
            _reasonLabel.style.color = new Color(0.76f, 0.85f, 0.82f, 1f);
            _reasonLabel.style.marginTop = 6;
            Ui.Show(_reasonLabel, false);

            // lane B453: the key help as key badges (was "[↑↓] Select    [Enter] Confirm    [Esc] Dismiss" text)
            var hint = new KeyBadgeRow(_panel, "cloister-keys", 3);
            hint.Root.style.marginTop = 4;
            hint.Show(Hints);

            Ui.Show(_panel, false);

            _statusNotice = Ui.Label(Ui.Safe(root), "pc-speed-notice");
            _statusNotice.name = "cloister-status";
            _statusNotice.pickingMode = PickingMode.Ignore;
            _statusNotice.style.position = Position.Absolute;
            _statusNotice.style.top = 24;
            _statusNotice.style.left = Length.Percent(50);
            _statusNotice.style.translate = new Translate(Length.Percent(-50), 0);
            _statusNotice.style.paddingLeft = 16;
            _statusNotice.style.paddingRight = 16;
            _statusNotice.style.paddingTop = 8;
            _statusNotice.style.paddingBottom = 8;
            _statusNotice.style.fontSize = 19;
            _statusNotice.style.color = new Color(0.945f, 0.914f, 0.804f, 1f);
            _statusNotice.style.backgroundColor = new Color(0.051f, 0.141f, 0.176f, 0.92f);
            _statusNotice.style.borderTopWidth = _statusNotice.style.borderBottomWidth =
                _statusNotice.style.borderLeftWidth = _statusNotice.style.borderRightWidth = 1;
            _statusNotice.style.borderTopColor = _statusNotice.style.borderBottomColor =
                _statusNotice.style.borderLeftColor = _statusNotice.style.borderRightColor = new Color(0.298f, 0.467f, 0.478f, 1f);
            _statusNotice.style.borderTopLeftRadius = _statusNotice.style.borderTopRightRadius =
                _statusNotice.style.borderBottomLeftRadius = _statusNotice.style.borderBottomRightRadius = 4;
            Ui.Show(_statusNotice, false);
        }

        /// <summary>Captures the reward item name when the Destruction Sphere chest opens during a skip.</summary>
        internal void OnPickup(PickupClaim claim, string formattedName)
        {
            if (!_state.Active && !_speedHeld) return;
            if (string.IsNullOrEmpty(formattedName)) return;
            _prizeName = formattedName;
        }

        /// <summary>
        /// Called before <see cref="PauseView"/> reads Escape / MouseBack and before
        /// <see cref="GameInput.Poll"/> forwards physical keys to the game.
        /// Returns true if Escape or MouseBack was consumed by the cloister UI.
        /// </summary>
        internal bool ReadInput(GameHost host, FfxGame game)
        {
            _host = host;
            _game = game;
            if (!FfxuKeys.HotkeysFree(host) || PcMenuRouting.Claimed) return false;

            var k = Keyboard.current;
            var p = Gamepad.current;
            bool escape = k?.escapeKey.wasPressedThisFrame == true;
            bool mouseBack = PcMenuRouting.MouseBack;

            if (_state.Active)
            {
                if (escape)
                {
                    CancelSkip(game, host);
                    return true;
                }
                return false;
            }

            if (!_panelVisible) return false;

            // A click on the panel is the panel's: keep the button from the game until it is let go (this runs before
            // GameInput.Poll, so the press never reaches the game, and the field doesn't see Tidus clicked at).
            if (Mouse.current is { } mouse && mouse.leftButton.wasPressedThisFrame && PointerOverPanel(mouse))
                GameInput.BlockHeldInput();

            bool padBack = p?.buttonEast.wasPressedThisFrame == true;
            // lane B41: in Third and First person E and Q are the game's confirm and cancel, so they answer this offer too
            bool ownCancel = GameInput.OwnModeKeys && FfxuKeys.PressedFree(host, k, FfxuAction.OwnCancel);
            if (escape || mouseBack || padBack || ownCancel)
            {
                // the pad's Cancel would also reach the game (the field menu's button on some layouts)
                if (padBack) GameInput.BlockHeldInput();
                if (ownCancel) GameInput.WithholdUntilReleased(FfxuKeys.ScanOf(FfxuAction.OwnCancel));
                PickChoice(2);
                return true;
            }

            bool padUp = p?.dpad.up.wasPressedThisFrame == true, padDown = p?.dpad.down.wasPressedThisFrame == true;
            bool up = k?.upArrowKey.wasPressedThisFrame == true || padUp;
            bool down = k?.downArrowKey.wasPressedThisFrame == true || padDown;
            if (up || down)
            {
                if (k?.upArrowKey.wasPressedThisFrame == true) GameInput.WithholdUntilReleased(ArrowUpScan);
                if (k?.downArrowKey.wasPressedThisFrame == true) GameInput.WithholdUntilReleased(ArrowDownScan);
                // the d-pad has no scan code to withhold: keep every held control until let go (it would walk Tidus)
                if (padUp || padDown) GameInput.BlockHeldInput();
                MoveCursor(up ? -1 : 1);
            }

            bool enter = k?.enterKey.wasPressedThisFrame == true || k?.numpadEnterKey.wasPressedThisFrame == true;
            bool confirmKey = k?.cKey.wasPressedThisFrame == true;
            bool space = k?.spaceKey.wasPressedThisFrame == true;
            bool padConfirm = p?.buttonSouth.wasPressedThisFrame == true;
            bool ownConfirm = GameInput.OwnModeKeys && FfxuKeys.PressedFree(host, k, FfxuAction.OwnConfirm);
            if (enter || confirmKey || space || padConfirm || ownConfirm)
            {
                if (ownConfirm) GameInput.WithholdUntilReleased(FfxuKeys.ScanOf(FfxuAction.OwnConfirm));
                if (enter) GameInput.WithholdUntilReleased(EnterScan);
                if (confirmKey) GameInput.WithholdUntilReleased(ConfirmKeyScan);
                if (space) GameInput.WithholdUntilReleased(SpaceScan);
                // the pad's Confirm would also reach the game: a check press on whatever Tidus faces
                if (padConfirm) GameInput.BlockHeldInput();
                // The dialogue's last confirm is still down on the frame the offer appears. It must not also pick
                // the highlighted row (NameEntryView drops that same frame).
                if (!OfferConfirmBlocked(Time.frameCount, _openedFrame) && !_greyed[_cursor]) PickChoice(_cursor);
            }

            return false;
        }

        private bool PointerOverPanel(Mouse mouse)
        {
            if (_panel.panel is not { } panel) return false;
            Vector2 screen = mouse.position.ReadValue();
            Vector2 at = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screen.x, Screen.height - screen.y));
            return _panel.worldBound.Contains(at);
        }

        /// <summary>Programmatic choice trigger for tests and self-checks (0=prize+skip, 1=skip only, 2=manual).</summary>
        internal bool PickChoice(int choice)
        {
            if ((uint)choice >= 3) return false;
            if (choice == 0 && _greyed[0]) return false;
            _offer.Dismiss(_state.Visit);
            HidePanel();
            if (choice == 2)
            {
                Debug.Log($"ffx cloister: player chose manual (room {_state.Room}, visit {_state.Visit})");
                return true;
            }
            return StartSkip(choice == 0);
        }

        private bool StartSkip(bool takePrize)
        {
            if (_game == null || _host == null) return false;
            if (Ui.Instance?.Pause is { Skipping: true } pause)
                pause.CancelSkip(_game, CutsceneSkip.StopReason.Ui);

            _prizeName = null;
            _confirmer.ResetAll();
            if (!_game.CloisterStart(takePrize))
            {
                ShowNotice("Skip unavailable right now", Time.realtimeSinceStartupAsDouble + CloisterRules.ResultNoticeSeconds);
                return false;
            }
            if (!_speedHeld)
            {
                _savedSpeed = PlayerSpeed(_game);
                _speedHeld = true;
            }
            _startPendingUntil = Time.realtimeSinceStartupAsDouble + 1.0;
            _game.SetSpeed(CutsceneSkip.CloisterSkipSpeed);
            ShowNotice(takePrize ? "Opening the Destruction Sphere chest…" : "Skipping the trial…", 0);
            Debug.Log($"ffx cloister: started skip (room {_state.Room}, takePrize={takePrize}, savedSpeed={_savedSpeed})");
            return true;
        }

        internal void CancelSkip(FfxGame? game, GameHost? host)
        {
            game?.CloisterCancel();
            game?.CloisterClear();
            _prizeName = null;
            ReleaseSpeed(game, host);
            ShowNotice("Skip cancelled", Time.realtimeSinceStartupAsDouble + CloisterRules.ResultNoticeSeconds);
            LastResult = "Skip cancelled";
        }

        /// <summary>Lane B443: the speed to give back: the player's, not a menu's or a mini-game's ×1 hold.</summary>
        private static double PlayerSpeed(FfxGame game)
        {
            double speed = Ui.Instance?.Pause is { } pause ? pause.PlayerSpeed(game) : game.Speed;
            return speed > 0 ? speed : 1.0;
        }

        private void ReleaseSpeed(FfxGame? game, GameHost? host)
        {
            _confirmer.ResetAll();
            host?.ClearTap(CutsceneSkip.ConfirmScan);
            if (!_speedHeld) return;
            _speedHeld = false;
            _startPendingUntil = 0;
            if (game != null && CloisterRules.SpeedToGiveBack(game.Speed, _savedSpeed, _handPicked) is { } back)
                game.SetSpeed(back);
            _handPicked = false;
        }

        private void MoveCursor(int delta)
        {
            _cursor = (_cursor + delta + 3) % 3;
            PresentChoices();
        }

        private void OnRowSelect(int row, bool confirm)
        {
            if ((uint)row >= 3) return;
            _cursor = row;
            PresentChoices();
            if (confirm && !_greyed[row]) PickChoice(row);
        }

        private void PresentChoices()
        {
            _choices.Present(CloisterRules.Choices, _cursor, (int)_state.Visit + 1, null, _onRowSelect, null, _greyed);
        }

        private void HidePanel()
        {
            if (!_panelVisible) return;
            _panelVisible = false;
            Ui.Show(_panel, false);
        }

        private void ShowNotice(string text, double until)
        {
            _noticeText = text;
            _noticeUntil = until;
            Ui.Text(_statusNotice, text);
            if (!_noticeVisible)
            {
                _noticeVisible = true;
                Ui.Show(_statusNotice, true);
            }
        }

        private void HideNotice()
        {
            if (!_noticeVisible) return;
            _noticeVisible = false;
            _noticeUntil = 0;
            Ui.Show(_statusNotice, false);
        }

        internal void Tick(GameHost host, FfxGame game, Snapshot s, bool uiBlocked, double now)
        {
            _host = host;
            _game = game;
            // Lane B332: the skip's Confirm taps are FFXU's own input, so they go on in an unfocused window: while the
            // skip may send them it holds the host's auto-input (the game told active) and on every other tick it lets go
            // (the skip ended, a choice stopped it, a menu, a battle, a map change, the view blocked). One sync a tick.
            _input.Sync(host, TickCore(host, game, s, uiBlocked, now));
        }

        /// <summary>The tick's work; true when the skip may send its Confirm now (<see cref="CloisterRules.SendsInput"/>).</summary>
        private bool TickCore(GameHost host, FfxGame game, Snapshot s, bool uiBlocked, double now)
        {
            if (game.CloisterStateBytes(_wire) >= CloisterState.WireBytes
                && CloisterState.TryDecode(_wire, out var decoded))
            {
                _state = decoded;
            }
            else
            {
                HidePanel();
                if (_speedHeld) ReleaseSpeed(game, host);
                return false;
            }

            // Handle active skip: confirm plain dialogue boxes using CutsceneSkip's exact rule.
            if (_state.Active)
            {
                _startPendingUntil = 0;
                HidePanel();
                if (!_speedHeld)
                {
                    _savedSpeed = PlayerSpeed(game);
                    _speedHeld = true;
                    game.SetSpeed(CutsceneSkip.CloisterSkipSpeed);
                }

                string progress = CloisterRules.ProgressLine(_state);
                if (progress.Length > 0 && (!uiBlocked))
                    ShowNotice(progress, 0);
                else if (uiBlocked)
                    HideNotice();

                // Stop cleanly if a choice window, name entry or blocking menu appears on the snapshot.
                if (CutsceneSkip.HasChoice(s))
                {
                    game.CloisterCancel();
                    game.CloisterClear();
                    _prizeName = null;
                    ReleaseSpeed(game, host);
                    LastResult = "Skip stopped: a choice opened";
                    ShowNotice(LastResult, now + CloisterRules.ResultNoticeSeconds);
                    return false;
                }

                // Lane B332: the window's focus is not an input. Unfocused, the skip's hold stands in for it, so its
                // Confirm goes on as in a focused window while the player's own keys still wait for the window.
                bool canConfirm = CloisterRules.SendsInput(skipActive: true, s, uiBlocked);

                if (canConfirm)
                {
                    uint hidden = PickupToasts.Active ? game.PickupHidden(s.Update) : 0u;
                    _confirmer.Tick(s, hidden, _tapConfirm);
                }
                else
                {
                    _confirmer.Reset();
                }
                return canConfirm;
            }

            // Handle completed / stopped outcome once and clear it natively.
            if (_state.SkipState is CloisterState.StateDone or CloisterState.StateStopped)
            {
                ReleaseSpeed(game, host);
                string result = CloisterRules.ResultLine(_state, _prizeName);
                game.CloisterClear();
                if (result.Length > 0)
                {
                    LastResult = result;
                    Debug.Log($"ffx cloister: {result} (room {_state.Room}, story {_state.Story}, chestOpen={_state.ChestOpen})");
                    ShowNotice(result, now + CloisterRules.ResultNoticeSeconds);
                }
                _prizeName = null;
            }
            else if (_speedHeld && now >= _startPendingUntil)
            {
                ReleaseSpeed(game, host);
            }

            // Expire finished notice.
            if (_noticeVisible && _noticeUntil > 0 && (now >= _noticeUntil || uiBlocked))
                HideNotice();

            // Update offer panel visibility (zero-allocation cached setting).
            // Wait until the trial room's 3D map is loaded and visible so loading directly from the title screen
            // never flashes the panel over the title screen before the field appears.
            bool ask = CloisterRules.AskEnabled;
            bool sceneReady = CloisterRules.IsSceneReady(
                host.StartupPackPending,
                s.World.MapChange,
                s.World.SceneLoading,
                s.World.Map,
                _state.Room,
                s.World.Level,
                StateView3D.Instance?.MapLevel);
            bool showOffer = _offer.Update(
                _state,
                ask,
                CloisterRules.IsOfferUiBlocked(s, sceneReady, uiBlocked),
                now);
            if (!showOffer)
            {
                HidePanel();
                return false;
            }

            bool grey1 = CloisterRules.Choice1Greyed(_state, out string reason);
            if (!_panelVisible || _presentedVisit != _state.Visit || _greyed[0] != grey1)
            {
                bool firstOpen = !_panelVisible || _presentedVisit != _state.Visit;
                _presentedVisit = _state.Visit;
                _greyed[0] = grey1;
                if (firstOpen) _cursor = CloisterRules.InitialCursor(_state);
                PresentChoices();
                if (grey1 != _greyedShown || firstOpen)
                {
                    _greyedShown = grey1;
                    Ui.Text(_reasonLabel, reason);
                    Ui.Show(_reasonLabel, grey1 && reason.Length > 0);
                }
                if (!_panelVisible)
                {
                    _panelVisible = true;
                    _openedFrame = Time.frameCount;
                    Ui.Show(_panel, true);
                    Debug.Log($"ffx cloister: offer shown for {_state.TrialName} (room {_state.Room}, story {_state.Story}, hasChest={_state.HasChest}, chestOpen={_state.ChestOpen})");
                }
            }
                    return false;
        }

        internal void Dispose()
        {
            if (_state.Active || _speedHeld)
                CancelSkip(_game, _host);
            _input.Release();
        }
    }
}
