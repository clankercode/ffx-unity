#nullable enable
using System;
using FFXU.Api;
using FFXU.Interop;

namespace FFXU.Runtime.UI.Cloister
{
    /// <summary>
    /// Lane B33 (cloister-skip): pure offer visibility, greyed-row and status text rules.
    /// Kept free of Unity UI objects so EditMode tests exercise every branch directly.
    /// </summary>
    internal static class CloisterRules
    {
        /// <summary>
        /// Lane B332: whether the cloister skip sends its Confirm this tick: while it runs and nothing stops it (the
        /// view blocked by a menu, a battle, the game paused, a map or scene change, a blocking menu, name entry). The
        /// window's focus is not an input here: unfocused, the skip holds the host's auto-input
        /// (<see cref="CloisterView"/>) and its taps go on as in a focused window.
        /// </summary>
        internal static bool SendsInput(bool skipActive, FFXU.Api.Snapshot s, bool uiBlocked) =>
            skipActive && !uiBlocked
            && !s.World.Battle && !s.World.Paused && !s.World.MapChange && !s.World.SceneLoading
            && !CutsceneSkip.HasBlockingMenu(s) && !CutsceneSkip.HasNameEntry(s);

        internal const string PanelTitle = "Cloister of Trials";
        internal const string ChoicePrize = "Skip it + Destruction Sphere";
        internal const string ChoiceTrialOnly = "Skip it";
        internal const string ChoiceManual = "Play it myself";

        internal const string PrizeUnavailableReason =
            "This cloister's prize can't be taken by the skip yet; it stays for you.";
        internal const string PrizeTakenReason = "This cloister's prize is already yours.";
        internal const string PrizeTimedOutReason =
            "The chest request is still in flight; it isn't sent again this visit.";

        internal const double ControlHoldSeconds = 0.5;
        internal const double ResultNoticeSeconds = 5.0;

        internal static readonly string[] Choices = { ChoicePrize, ChoiceTrialOnly, ChoiceManual };

        /// <summary>Command-line override (<c>--cloister-skip=ask|off</c>), read once so steady-state ticks allocate nothing.</summary>
        internal static readonly bool? ForcedAsk = ParseSetting(GameSettings.Arg("cloister-skip"));

        internal static bool? ParseSetting(string? value) => value?.ToLowerInvariant() switch
        {
            "ask" or "on" or "true" => true,
            "off" or "false" => false,
            _ => null,
        };

        /// <summary>Whether the offer panel is enabled (command line over saved Game page setting).</summary>
        internal static bool AskEnabled => ForcedAsk ?? UserSettings.Current.CloisterSkipAsk;

        /// <summary>
        /// Whether the trial room's 3D field scene is actually loaded and displayed (so a direct
        /// load from the title screen never shows the offer panel over the title screen).
        /// </summary>
        internal static bool IsSceneReady(
            bool startupPackPending,
            bool mapChange,
            bool sceneLoading,
            int worldMap,
            int trialRoom,
            string? worldLevel,
            string? viewMapLevel) =>
            !startupPackPending
            && !mapChange
            && !sceneLoading
            && worldMap == trialRoom
            && !string.IsNullOrEmpty(worldLevel)
            && worldLevel.StartsWith("/map/", StringComparison.Ordinal)
            && string.Equals(viewMapLevel, worldLevel, StringComparison.Ordinal);

        /// <summary>
        /// Whether UI or live game-menu state blocks showing the cloister offer panel on this frame.
        /// Delegates menu checks to <see cref="CutsceneSkip.HasBlockingMenu"/> and
        /// <see cref="CutsceneSkip.HasNameEntry"/> so stale battle-only fields (such as
        /// <c>Menus.BattleWindow</c> left non-zero after a fight) never hide the offer on the field.
        /// </summary>
        internal static bool IsOfferUiBlocked(Snapshot s, bool sceneReady, bool uiBlocked) =>
            !sceneReady
            || uiBlocked
            || CutsceneSkip.HasBlockingMenu(s)
            || CutsceneSkip.HasNameEntry(s);

        /// <summary>
        /// Whether choice 1 (take the Destruction Sphere's prize) is greyed out, and why.
        /// </summary>
        internal static bool Choice1Greyed(in CloisterState state, out string reason)
        {
            if (!state.HasChest)
            {
                reason = PrizeUnavailableReason;
                return true;
            }
            if (state.ChestOpen)
            {
                reason = PrizeTakenReason;
                return true;
            }
            if (state.ChestTimedOut)
            {
                reason = PrizeTimedOutReason;
                return true;
            }
            reason = "";
            return false;
        }

        /// <summary>
        /// Review of lane B443: the speed the cloister skip gives back when its ×8 hold ends, or null to leave the
        /// game's speed alone. Only the skip's own ×8 goes back; a speed picked by hand while it ran stays, even a
        /// hand-picked ×8 (the cutscene skip's B215 rule: the value alone can't tell the two apart).
        /// </summary>
        internal static double? SpeedToGiveBack(double current, double saved, bool handPicked) =>
            !handPicked && Math.Abs(current - CutsceneSkip.CloisterSkipSpeed) <= 1e-6 ? saved : null;

        /// <summary>First actionable choice when the panel opens (skips choice 1 if greyed).</summary>
        internal static int InitialCursor(in CloisterState state) => Choice1Greyed(state, out _) ? 1 : 0;

        /// <summary>Short single-line progress text while a cloister skip runs.</summary>
        internal static string ProgressLine(in CloisterState state) => state.SkipState switch
        {
            CloisterState.StateOpeningChest => "Opening the Destruction Sphere chest…",
            CloisterState.StateStepping or CloisterState.StateFallback => "Skipping the trial…",
            _ => "",
        };

        /// <summary>Short single-line result text once a cloister skip ends or stops.</summary>
        internal static string ResultLine(in CloisterState state, string? prizeName)
        {
            if (state.SkipState == CloisterState.StateDone)
            {
                if (state.PrizeTaken)
                    return !string.IsNullOrEmpty(prizeName)
                        ? $"Prize taken: {prizeName} · Trial skipped"
                        : "Trial skipped · Destruction Sphere prize taken";
                return "Trial skipped";
            }
            if (state.SkipState == CloisterState.StateStopped)
            {
                return state.StopReason switch
                {
                    CloisterState.StopChoice => "Skip stopped: a choice opened",
                    CloisterState.StopBattle => "Skip stopped: a battle began",
                    CloisterState.StopChestTimeout => "Skip stopped: chest did not open in time",
                    CloisterState.StopTimeout => "Skip stopped: timed out",
                    CloisterState.StopCancelled => "Skip cancelled",
                    CloisterState.StopUnsafe => "Skip unavailable right now",
                    CloisterState.StopLeft => "Skip stopped: you left the cloister",
                    _ => "Skip stopped",
                };
            }
            return "";
        }
    }

    /// <summary>
    /// Tracks once-per-visit offer visibility after ~0.5 s of player control in an unfinished trial room.
    /// </summary>
    internal sealed class CloisterOfferState
    {
        private uint _visit;
        private uint _dismissedVisit;
        private double _controlSince = -1;
        private bool _shown;

        internal bool Shown => _shown;

        internal void Dismiss(uint visit)
        {
            _dismissedVisit = visit;
            _shown = false;
            _controlSince = -1;
        }

        internal void Reset()
        {
            _visit = 0;
            _dismissedVisit = 0;
            _controlSince = -1;
            _shown = false;
        }

        /// <summary>
        /// Evaluates whether the offer panel should be visible on this frame.
        /// Hiding because another UI covers the screen does not dismiss the offer for this visit.
        /// </summary>
        internal bool Update(in CloisterState state, bool settingAsk, bool uiBlocked, double now)
        {
            if (state.Visit != _visit)
            {
                // The native visit count only rises while a game runs; a lower number means it started again (a game
                // restart resets it), so a choice made on an old visit must not hide the offer on a new one (B268).
                if (state.Visit < _visit) _dismissedVisit = 0;
                _visit = state.Visit;
                _controlSince = -1;
                _shown = false;
            }

            if (!settingAsk || !state.Unfinished || state.Active || state.Visit == 0 || _dismissedVisit == state.Visit)
            {
                _controlSince = -1;
                _shown = false;
                return false;
            }

            if (uiBlocked || !state.SafeNow || state.ChoiceOpen)
            {
                if (!_shown) _controlSince = -1;
                return false;
            }

            if (_shown) return true;

            bool ready = state.PlayerControl && !state.AnyMsgOpen;
            if (!ready)
            {
                _controlSince = -1;
                return false;
            }

            if (_controlSince < 0) _controlSince = now;
            if (now - _controlSince < CloisterRules.ControlHoldSeconds) return false;
            _shown = true;
            return true;
        }
    }
}
