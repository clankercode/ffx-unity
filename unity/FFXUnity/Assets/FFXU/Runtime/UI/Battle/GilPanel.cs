#nullable enable
using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B374: the game's battle gil entry (Yojimbo's Pay, Bribe, Spare Change) drawn in the command window: the
    /// amount's digits with the game's own cursor digit lit, ▲/▼ over each digit, the gil held and the gil left, and
    /// Max / Clear / Confirm / Back. FFXU's earlier window drew it as one "Gil" row, whose click or Enter confirmed
    /// whatever the game held (0 at first: Yojimbo then leaves, a Bribe is wasted).
    /// The keys and the pad's arrows reach the game as they did (its own rules move the digit and the amount). The
    /// mouse sets a target and <see cref="Walk"/> taps the game's arrows, a few updates apart, until it holds it;
    /// the Confirm button taps Confirm only when the game holds the amount shown and it is above 0.
    /// </summary>
    internal sealed class GilPanel
    {
        internal readonly VisualElement Root;
        private readonly Label _title, _held, _left, _note;
        private readonly VisualElement _digits;
        private readonly Label[] _digit = new Label[GilEntry.MaxPlaces];
        private readonly Label[] _up = new Label[GilEntry.MaxPlaces], _down = new Label[GilEntry.MaxPlaces];
        private readonly VisualElement[] _column = new VisualElement[GilEntry.MaxPlaces];
        private readonly Label _max, _clear, _confirm, _back;
        private GilEntry _shown;
        private int _shownAmount = -1, _shownDigit = -1, _shownPlaces = -1, _shownOwned = -1, _shownLeft = -1, _shownCommand = -1;
        private bool _shownConfirmable;

        /// <summary>The amount a mouse walk is taking the game to (-1: none).</summary>
        internal int Target { get; private set; } = -1;
        /// <summary>Set by a Confirm click: confirm once the game holds <see cref="Target"/> (or now, with no walk).</summary>
        internal bool ConfirmPending { get; private set; }
        /// <summary>Set once a Confirm tap has been sent, until the gil window closes or the lock times out.</summary>
        internal bool ConfirmLocked { get; private set; }
        /// <summary>True while any open <see cref="GilPanel"/> has a Confirm tap in flight (for <c>GuardGilInput</c>).</summary>
        internal static bool AnyConfirmLocked { get; private set; }
        private double _confirmLockedAt;
        private const double ConfirmLockSeconds = 1.5;
        private int _attempts;
        /// <summary>When the walk last saw the game's amount or cursor change (or was asked): it gives up 2 s after.</summary>
        private double _requested;
        private int _seenAmount = -1, _seenDigit = -1;
        private uint _sentAt;
        private bool _waiting;
        /// <summary>For the checks: taps the walk sent and Confirms sent, and the amount the game held at each Confirm.</summary>
        internal static int WalkTaps, Confirms, LastConfirmedAmount = -1;
        internal static int RefusedConfirms;
        /// <summary>The most taps one walk sends (9 places × 9 steps + cursor moves fit well within it).</summary>
        private const int MaxTaps = 200;

        /// <summary>True while any key the gil walk or its Confirm taps is still queued, held, or in its release gap.</summary>
        internal static bool AnyWalkTapBusy(Func<int, bool> isTapBusy) =>
            isTapBusy(GilEntry.Up) || isTapBusy(GilEntry.Down) || isTapBusy(GilEntry.Left)
            || isTapBusy(GilEntry.Right) || isTapBusy(GilEntry.Confirm);
        internal bool Open { get; private set; }
        internal Label ConfirmButton => _confirm;
        internal Label MaxButton => _max;
        internal Label ClearButton => _clear;
        internal Label BackButton => _back;
        internal Label UpButton(int place) => _up[ColumnOf(place)];
        internal Label DownButton(int place) => _down[ColumnOf(place)];
        private int ColumnOf(int place) => Math.Max(0, Math.Min(GilEntry.MaxPlaces - 1, _shown.Places - 1 - place));

        internal GilPanel(VisualElement parent, Action back)
        {
            Root = new VisualElement { name = "battle-gil", pickingMode = PickingMode.Ignore };
            Root.AddToClassList("gil-entry");
            parent.Add(Root);
            _title = Ui.Label(Root, "gil-title");
            _digits = new VisualElement { name = "gil-digits", pickingMode = PickingMode.Ignore };
            _digits.AddToClassList("gil-digits");
            Root.Add(_digits);
            for (int c = 0; c < GilEntry.MaxPlaces; c++)
            {
                int column = c;
                var col = new VisualElement { pickingMode = PickingMode.Ignore };
                col.AddToClassList("gil-column");
                _digits.Add(col);
                _column[c] = col;
                _up[c] = Button(col, "▲", "gil-step", () => Step(column, +1));
                _digit[c] = Ui.Label(col, "gil-digit");
                _digit[c].pickingMode = PickingMode.Position;
                _digit[c].RegisterCallback<ClickEvent>(e => { if (e.button == 0) { Aim(column); e.StopPropagation(); } });
                _down[c] = Button(col, "▼", "gil-step", () => Step(column, -1));
            }
            var unit = Ui.Label(_digits, "gil-unit", "gil");
            unit.pickingMode = PickingMode.Ignore;
            _held = Ui.Label(Root, "gil-line");
            _left = Ui.Label(Root, "gil-line");
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("gil-buttons");
            Root.Add(row);
            _max = Button(row, "Max", "gil-button", () => Request(_shown.Cap, false));
            _clear = Button(row, "Clear", "gil-button", () => Request(0, false));
            _confirm = Button(row, "Pay", "gil-button", ClickConfirm);
            _confirm.AddToClassList("gil-confirm");
            _back = Button(row, "Back", "gil-button", () => { Cancel(); back(); });
            _note = Ui.Label(Root, "gil-note");
            Ui.Show(Root, false);
        }

        private static Label Button(VisualElement parent, string text, string style, Action click)
        {
            var b = Ui.Label(parent, style, text);
            b.pickingMode = PickingMode.Position;
            b.RegisterCallback<ClickEvent>(e =>
            {
                if (e.button != 0) return;
                click();
                e.StopPropagation();
            });
            return b;
        }

        /// <summary>The command's own name for the Confirm button: Pay for Yojimbo, Bribe, Spare Change's own.</summary>
        internal static string ConfirmName(int command) => command switch
        {
            0x3122 => "Pay",
            0x3121 => "Bribe",
            _ => "Offer",
        };

        internal static string Digits(int value) => value.ToString(CultureInfo.InvariantCulture);

        internal void Render(in GilEntry e, string title)
        {
            Open = true;
            _shown = e;
            Ui.Show(Root, true);
            Root.EnableInClassList("gil-classic", Looks.LiveLook.Classic);
            if (e.Command != _shownCommand)
            {
                _shownCommand = e.Command;
                Ui.Text(_confirm, ConfirmName(e.Command));
                Cancel();
                UnlockConfirm();
            }
            Ui.Text(_title, title);
            if (e.Amount != _shownAmount || e.Digit != _shownDigit || e.Places != _shownPlaces)
            {
                _shownAmount = e.Amount; _shownDigit = e.Digit; _shownPlaces = e.Places;
                for (int c = 0; c < GilEntry.MaxPlaces; c++)
                {
                    bool show = c < e.Places;
                    Ui.Show(_column[c], show);
                    if (!show) continue;
                    int place = e.Places - 1 - c;
                    Ui.Text(_digit[c], Digits(GilEntry.DigitOf(e.Amount, place)));
                    _column[c].EnableInClassList("gil-column-on", place == e.Digit);
                }
            }
            if (e.Owned != _shownOwned)
            {
                _shownOwned = e.Owned;
                Ui.Text(_held, "Gil held  " + Digits(e.Owned));
            }
            if (e.Remaining != _shownLeft)
            {
                _shownLeft = e.Remaining;
                Ui.Text(_left, "After  " + Digits(e.Remaining));
            }
            if (e.Confirmable != _shownConfirmable || _confirm.text.Length == 0)
            {
                _shownConfirmable = e.Confirmable;
                _confirm.EnableInClassList("gil-button-off", !e.Confirmable);
            }
            Ui.Text(_note, e.Confirmable ? "" : "Set an amount: 0 gil " + (e.Command == 0x3122 ? "dismisses Yojimbo." : "is wasted."));
        }

        internal void Hide()
        {
            if (!Open) return;
            Open = false;
            Cancel();
            UnlockConfirm();
            _shownCommand = -1;
            Ui.Show(Root, false);
        }

        internal void Cancel()
        {
            Target = -1;
            ConfirmPending = false;
            _aimPlace = -1;
            _waiting = false;
            _attempts = 0;
            _seenAmount = -1;
            _seenDigit = -1;
        }

        private void LockConfirm(double now)
        {
            ConfirmLocked = true;
            AnyConfirmLocked = true;
            _confirmLockedAt = now;
        }

        private void UnlockConfirm()
        {
            ConfirmLocked = false;
            AnyConfirmLocked = false;
        }

        private void Step(int column, int dir)
        {
            if (ConfirmLocked || !_shown.Valid || column >= _shown.Places) return;
            int place = _shown.Places - 1 - column;
            int from = Target >= 0 ? Target : _shown.Amount;
            Request(_shown.StepTarget(from, place, dir), false);
        }

        /// <summary>A click on a digit: walks the game's cursor there (the amount stays).</summary>
        private void Aim(int column)
        {
            if (ConfirmLocked || !_shown.Valid || column >= _shown.Places) return;
            Request(Target >= 0 ? Target : _shown.Amount, false, _shown.Places - 1 - column);
        }
        private int _aimPlace = -1;

        private void ClickConfirm()
        {
            if (ConfirmLocked) return;
            int target = Target >= 0 ? Target : _shown.Amount;
            if (target <= 0) { RefusedConfirms++; return; }
            Request(target, true);
        }

        internal void Request(int target, bool confirm) => Request(target, confirm, -1);

        private CursorWalk _walk; // lane B476: the walk to the amount asked for

        private void Request(int target, bool confirm, int aim)
        {
            if (ConfirmLocked || !_shown.Valid) return;
            _aimPlace = aim;
            Target = _shown.Clamp(target);
            ConfirmPending = confirm && Target > 0;
            _walk.Begin(); // lane B476: one amount asked for
            _attempts = 0;
            _requested = Time.realtimeSinceStartupAsDouble;
        }

        /// <summary>
        /// Once a frame while open: taps the next arrow toward <see cref="Target"/> (and Confirm at it, when asked),
        /// waiting for the game to take each tap. Any key or pad press the player makes cancels the walk.
        /// </summary>
        internal void Walk(FFXU.Runtime.GameHost? host, uint update, bool playerPressed)
        {
            if (!Open) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (ConfirmLocked)
            {
                if (!BattleData.Shared.GilOpen || now - _confirmLockedAt > ConfirmLockSeconds) UnlockConfirm();
                else return;
            }
            if (Target < 0) return;
            if (host == null || playerPressed) { Cancel(); return; }
            var e = BattleData.Shared.Gil;
            _walk.Observe((int)(e.Amount & 0x3fffffff), e.Digit); // lane B476: the entry, as the game shows it
            if (e.Amount != _seenAmount || e.Digit != _seenDigit)
            {
                // progress: the game took a tap (a walk to the most is ~100 taps, several seconds at 30 updates/s)
                _seenAmount = e.Amount; _seenDigit = e.Digit;
                _requested = now;
            }
            if (now - _requested > 2.0 || _attempts > MaxTaps) { Cancel(); return; }
            if (AnyWalkTapBusy(host.IsScanTapBusy)) return;
            if (_waiting && update == _sentAt) return;
            _waiting = false;
            if (!BattleData.Shared.GilOpen || !e.Valid) return;
            int scan;
            if (e.Amount == Target && _aimPlace >= 0 && e.Digit != _aimPlace)
                scan = GilEntry.CursorStep(e.Digit, _aimPlace, e.Places);
            else
            {
                scan = e.Next(Target);
                if (scan == GilEntry.Confirm && !ConfirmPending) scan = 0;
            }
            if (scan == 0)
            {
                if (e.Amount == Target) Cancel();
                return;
            }
            if (scan == GilEntry.Confirm)
            {
                // the guard of the class: Confirm only for the exact amount shown, never 0, and never twice in flight
                if (!e.Confirmable || e.Amount != Target || e.Amount != _shown.Amount) { RefusedConfirms++; Cancel(); return; }
                Confirms++;
                LastConfirmedAmount = e.Amount;
                Debug.Log($"ffx gil: confirm {e.Amount} gil (window 0x{e.Window:x}, command 0x{e.Command:x}, held {e.Owned})");
                host.TapUpdates(scan, 2);
                Cancel();
                LockConfirm(now);
                return;
            }
            _attempts++;
            WalkTaps++;
            host.TapUpdates(scan, 2, _walk.Quiet(CursorWalk.MovesCursor(scan)));
            _sentAt = update;
            _waiting = true;
        }
    }
}
