#nullable enable
using System;
using FFXU.Api;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Ctrl+Shift+Right cutscene skip controller: skips movies through <see cref="Media.MovieView.Skip"/> and
    /// fast-forwards in-engine cutscenes at top game speed until control returns (or a choice, name entry, menu,
    /// battle, movie or cancel stops it), then restores the player's previous speed without modifying saved settings.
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
        /// <summary><c>g_SaveMachineState</c>'s idle value after a save or load finished.</summary>
        private const uint SaveIdle = 0xa;
        /// <summary>Blitzball match pool room (HUD windows read as open messages; never auto-confirm).</summary>
        internal const ushort BlitzMatchMap = 62;
        /// <summary>Game updates of sustained player control before ending fast-forward (~0.5 s game time, ~60 ms wall at 8×).</summary>
        internal const uint ControlHoldUpdates = 15;
        /// <summary>Minimum game updates between Confirm taps on plain open dialogue boxes.</summary>
        internal const uint TapGapUpdates = 8;

        private bool _hasControlSince;
        private uint _controlSinceUpdate;
        private uint _lastTapUpdate;
        private bool _hasTapped;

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
                || (m.SaveState != 0 && m.SaveState != SaveIdle)
                || s.SphereGrid.Open
                || m.BattleWindow != 0;
        }

        internal static bool IsTitleOrBootMap(ushort map) =>
            map == PcMenuRouting.TitleMap || map == OpeningView.ProjectLogoMap;

        internal static bool HasPlainOpenMessage(Snapshot s, uint hiddenMessages)
        {
            var list = s.Messages;
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (m.State != 2 || IsChoice(m) || m.Text.Length == 0) continue;
                if (m.Window < 32 && (hiddenMessages & (1u << m.Window)) != 0) continue;
                return true;
            }
            return false;
        }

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
                Cancel(setSpeed, StopReason.UserCancel, clearTap);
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
            _lastTapUpdate = 0;
            _hasTapped = false;
            setSpeed?.Invoke(SkipSpeed);
            return TriggerResult.Started;
        }

        internal bool Cancel(Action<double>? setSpeed, StopReason reason = StopReason.UserCancel, Action<int>? clearTap = null)
        {
            if (!Active) return false;
            Active = false;
            LastStop = reason;
            _hasControlSince = false;
            clearTap?.Invoke(ConfirmScan);
            setSpeed?.Invoke(SavedSpeed);
            return true;
        }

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
            Action<int>? clearTap = null)
        {
            if (!Active) return StopReason.None;
            if (uiBlocked)
            {
                Cancel(setSpeed, StopReason.Ui, clearTap);
                return StopReason.Ui;
            }
            if (s == null) return StopReason.None;

            StopReason stop = movieActive ? StopReason.Movie
                : IsTitleOrBootMap(s.World.Map) ? StopReason.Title
                : s.World.Map == BlitzMatchMap ? StopReason.Blitzball
                : s.World.Battle ? StopReason.Battle
                : s.World.Paused ? StopReason.Paused
                : HasNameEntry(s) ? StopReason.NameEntry
                : HasBlockingMenu(s) ? StopReason.Menu
                : HasChoice(s) ? StopReason.Choice
                : StopReason.None;

            if (stop != StopReason.None)
            {
                Cancel(setSpeed, stop, clearTap);
                return stop;
            }

            if (s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading)
            {
                clearTap?.Invoke(ConfirmScan);
                if (!_hasControlSince)
                {
                    _hasControlSince = true;
                    _controlSinceUpdate = s.Update;
                }
                else if (unchecked(s.Update - _controlSinceUpdate) >= ControlHoldUpdates)
                {
                    Cancel(setSpeed, StopReason.Control, clearTap);
                    return StopReason.Control;
                }
                return StopReason.None;
            }
            _hasControlSince = false;

            if (canTap && !s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading
                && HasPlainOpenMessage(s, hiddenMessages)
                && (!_hasTapped || unchecked(s.Update - _lastTapUpdate) >= TapGapUpdates))
            {
                _hasTapped = true;
                _lastTapUpdate = s.Update;
                Taps++;
                tapConfirm?.Invoke(ConfirmScan, 2);
            }
            return StopReason.None;
        }
    }
}
