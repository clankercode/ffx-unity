#nullable enable
using System;
using FFXU.Api;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Ctrl+Shift+Right cutscene skip controller: skips movies through <see cref="Media.MovieView.Skip"/> and
    /// fast-forwards in-engine cutscenes at top game speed until control returns (or a choice, name entry, menu,
    /// battle, pause or cancel stops it), then restores the player's previous speed without modifying saved settings.
    /// </summary>
    internal sealed class CutsceneSkip
    {
        internal enum StopReason
        {
            None,
            UserCancel,
            Control,
            Choice,
            NameEntry,
            Menu,
            Battle,
            Movie,
            Title,
            Blitzball,
            Paused,
            Ui,
            GameStopped,
        }

        internal enum TriggerResult
        {
            Ignored,
            SkippedMovie,
            Started,
            Cancelled,
        }

        /// <summary>Top game speed from <see cref="UserSettings.Speeds"/> (native clamp is 0.25–8×).</summary>
        internal static readonly double SkipSpeed = UserSettings.Speeds[UserSettings.Speeds.Length - 1];
        /// <summary>DirectInput Enter scan code for advancing plain cutscene dialogue boxes.</summary>
        internal const int ConfirmScan = 0x1c;
        /// <summary>Menu slot 0xe (<c>g_TkMenuMainActiveMask</c>): the game's name entry screen.</summary>
        internal const uint NameEntryMask = 0x4000;
        /// <summary>Message mode bit indicating the window is waiting for Confirm (<c>GameStateApi.g.cs</c>).</summary>
        internal const byte WaitingModeBit = 0x10;
        /// <summary>Blitzball match pool room (HUD windows read as open messages; never auto-confirm).</summary>
        internal const ushort BlitzMatchMap = 62;
        /// <summary>Game updates of sustained player control before ending fast-forward (~0.5 s game time, ~60 ms wall at 8×).</summary>
        internal const uint ControlHoldUpdates = 15;
        /// <summary>Minimum game updates between Confirm taps on plain waiting dialogue boxes.</summary>
        internal const uint TapGapUpdates = 8;
        /// <summary>Consecutive distinct snapshots the same waiting plain window must be seen before tapping.</summary>
        internal const int WaitingConfirmSnapshots = 2;
        /// <summary>Game updates to hold each Confirm tap (1 update so a press cannot bleed into a following choice).</summary>
        internal const int ConfirmTapHoldUpdates = 1;

        /// <summary>
        /// Shared plain-dialogue confirm pacer (reused by <see cref="Cloister.CloisterView"/>):
        /// requires <see cref="WaitingConfirmSnapshots"/> distinct updates on the same waiting plain window
        /// and at least <see cref="TapGapUpdates"/> between taps.
        /// </summary>
        internal struct PlainMessageConfirmer
        {
            private int _waitingWindowPlusOne;
            private uint _waitingUpdate;
            private int _waitingCount;
            private uint _lastTapUpdate;
            private bool _hasTapped;

            internal void Reset()
            {
                _waitingWindowPlusOne = 0;
                _waitingUpdate = 0;
                _waitingCount = 0;
            }

            internal void ResetAll()
            {
                Reset();
                _lastTapUpdate = 0;
                _hasTapped = false;
            }

            internal bool Tick(Snapshot s, uint hiddenMessages, Action<int, int>? tapConfirm)
            {
                int waitingWindow = FindWaitingPlainWindow(s, hiddenMessages);
                if (waitingWindow < 0)
                {
                    Reset();
                    return false;
                }
                int key = waitingWindow + 1;
                if (key != _waitingWindowPlusOne)
                {
                    _waitingWindowPlusOne = key;
                    _waitingUpdate = s.Update;
                    _waitingCount = 1;
                    return false;
                }
                if (s.Update != _waitingUpdate)
                {
                    _waitingUpdate = s.Update;
                    _waitingCount++;
                }
                if (_waitingCount >= WaitingConfirmSnapshots
                    && (!_hasTapped || unchecked(s.Update - _lastTapUpdate) >= TapGapUpdates))
                {
                    _hasTapped = true;
                    _lastTapUpdate = s.Update;
                    Reset();
                    tapConfirm?.Invoke(ConfirmScan, ConfirmTapHoldUpdates);
                    return true;
                }
                return false;
            }
        }

        private bool _hasControlSince;
        private uint _controlSinceUpdate;
        private PlainMessageConfirmer _confirmer;
        private bool _skippedMidMovie;

        internal bool Active { get; private set; }
        internal double SavedSpeed { get; private set; } = 1.0;
        internal StopReason LastStop { get; private set; }
        internal int Taps { get; private set; }

        /// <summary>True for an open/opening message window that presents a choice or selection.</summary>
        internal static bool IsChoice(Message m) =>
            m.State is 1 or 2 && ((m.Mode & 0x22) != 0 || m.Choice >= 0 || (m.Flags >> 8) > 0);

        internal static bool HasChoice(Snapshot s)
        {
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++)
                if (IsChoice(list[i])) return true;
            return false;
        }

        internal static bool HasNameEntry(Snapshot s) => (s.Menus.MainMask & NameEntryMask) != 0;

        internal static bool HasBlockingMenu(Snapshot s)
        {
            var m = s.Menus;
            return m.MainMask != 0
                || m.EscMenu
                || SaveLoadView.MachineShowsScreen(m.SaveState)
                || s.SphereGrid.Open
                || m.BattleWindow != 0;
        }

        internal static bool IsTitleOrBootMap(ushort map) =>
            map == PcMenuRouting.TitleMap || map == OpeningView.ProjectLogoMap;

        /// <summary>
        /// Returns the window index of an open plain dialogue box that is actively waiting for Confirm
        /// (<c>State == 2</c>, <c>(Mode &amp; 0x10) != 0</c>, not a choice, non-empty text, not hidden by a pickup toast),
        /// or <c>-1</c> if none is waiting.
        /// </summary>
        internal static int FindWaitingPlainWindow(Snapshot s, uint hiddenMessages)
        {
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m.State != 2 || (m.Mode & WaitingModeBit) == 0 || IsChoice(m) || m.Text.Length == 0) continue;
                if (m.Window < 32 && (hiddenMessages & (1u << m.Window)) != 0) continue;
                return m.Window;
            }
            return -1;
        }

        internal static bool HasPlainOpenMessage(Snapshot s, uint hiddenMessages) =>
            FindWaitingPlainWindow(s, hiddenMessages) >= 0;

        internal static bool CanStartInEngine(Snapshot? s, bool movieActive, bool uiBlocked) =>
            s != null
            && !movieActive
            && !uiBlocked
            && !s.World.PlayerControl
            && !s.World.Battle
            && !s.World.Paused
            && !IsTitleOrBootMap(s.World.Map)
            && s.World.Map != BlitzMatchMap
            && !HasBlockingMenu(s)
            && !HasChoice(s);

        internal TriggerResult OnChord(
            Snapshot? s,
            bool movieActive,
            Func<bool>? skipMovie,
            bool uiBlocked,
            double currentSpeed,
            Action<double>? setSpeed,
            Action<int>? clearTap = null)
        {
            if (Active)
            {
                Cancel(setSpeed, StopReason.UserCancel, clearTap, currentSpeed);
                return TriggerResult.Cancelled;
            }
            if (uiBlocked) return TriggerResult.Ignored;
            if (movieActive)
                return skipMovie != null && skipMovie() ? TriggerResult.SkippedMovie : TriggerResult.Ignored;
            if (!CanStartInEngine(s, false, false)) return TriggerResult.Ignored;
            Active = true;
            SavedSpeed = currentSpeed > 0 ? currentSpeed : 1.0;
            LastStop = StopReason.None;
            Taps = 0;
            _hasControlSince = false;
            _controlSinceUpdate = 0;
            _confirmer.ResetAll();
            _skippedMidMovie = false;
            setSpeed?.Invoke(SkipSpeed);
            return TriggerResult.Started;
        }

        internal bool Cancel(
            Action<double>? setSpeed,
            StopReason reason = StopReason.UserCancel,
            Action<int>? clearTap = null,
            double? currentSpeed = null)
        {
            if (!Active) return false;
            Active = false;
            LastStop = reason;
            _hasControlSince = false;
            _skippedMidMovie = false;
            ResetWaitingWindow();
            clearTap?.Invoke(ConfirmScan);
            // If the user/dev panel explicitly changed speed away from SkipSpeed while skipping, keep their choice.
            if (currentSpeed == null || Math.Abs(currentSpeed.Value - SkipSpeed) <= 1e-6)
                setSpeed?.Invoke(SavedSpeed);
            return true;
        }

        private void ResetWaitingWindow() => _confirmer.Reset();

        /// <summary>
        /// Advances an active fast-forward. Runs in <c>GameHost.Update()</c> after <c>View.Refresh</c> and before
        /// <c>GameInput.Poll</c>, so any stop condition clears queued Confirm taps in the same frame before native
        /// input is dispatched.
        /// </summary>
        internal StopReason Tick(
            Snapshot? s,
            bool movieActive,
            bool uiBlocked,
            bool canTap,
            uint hiddenMessages,
            Action<double>? setSpeed,
            Action<int, int>? tapConfirm,
            Action<int>? clearTap = null,
            Func<bool>? skipMovie = null,
            double? currentSpeed = null)
        {
            if (!Active) return StopReason.None;
            if (uiBlocked)
            {
                Cancel(setSpeed, StopReason.Ui, clearTap, currentSpeed);
                return StopReason.Ui;
            }
            if (s == null) return StopReason.None;

            if (movieActive)
            {
                clearTap?.Invoke(ConfirmScan);
                ResetWaitingWindow();
                if (skipMovie == null)
                {
                    Cancel(setSpeed, StopReason.Movie, clearTap, currentSpeed);
                    return StopReason.Movie;
                }
                if (!_skippedMidMovie && skipMovie())
                    _skippedMidMovie = true;
                return StopReason.None;
            }
            _skippedMidMovie = false;

            StopReason stop = IsTitleOrBootMap(s.World.Map) ? StopReason.Title
                : s.World.Map == BlitzMatchMap ? StopReason.Blitzball
                : s.World.Battle ? StopReason.Battle
                : s.World.Paused ? StopReason.Paused
                : HasNameEntry(s) ? StopReason.NameEntry
                : HasBlockingMenu(s) ? StopReason.Menu
                : HasChoice(s) ? StopReason.Choice
                : StopReason.None;

            if (stop != StopReason.None)
            {
                Cancel(setSpeed, stop, clearTap, currentSpeed);
                return stop;
            }

            if (s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
            {
                clearTap?.Invoke(ConfirmScan);
                ResetWaitingWindow();
                if (!_hasControlSince)
                {
                    _hasControlSince = true;
                    _controlSinceUpdate = s.Update;
                }
                else if (unchecked(s.Update - _controlSinceUpdate) >= ControlHoldUpdates)
                {
                    Cancel(setSpeed, StopReason.Control, clearTap, currentSpeed);
                    return StopReason.Control;
                }
                return StopReason.None;
            }
            _hasControlSince = false;

            if (!canTap || s.World.PlayerControl || s.World.MapChange || s.World.SceneLoading)
            {
                ResetWaitingWindow();
                return StopReason.None;
            }

            if (_confirmer.Tick(s, hiddenMessages, tapConfirm))
                Taps++;
            return StopReason.None;
        }
    }
}
