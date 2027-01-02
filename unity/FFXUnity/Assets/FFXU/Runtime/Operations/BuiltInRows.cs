// FFXU (lane B26, ops-cameras): the operations menu's first rows.
#nullable enable
using FFXU.Runtime.UI;
using UnityEngine;

namespace FFXU.Runtime.Operations
{
    /// <summary>
    /// The operations every build has (the camera mode's rows are <see cref="Cameras.CameraModes"/>'): the game speed,
    /// pause and step one update (the native frame-boundary seams), Save now and Load, and the FPS HUD and state overlay.
    /// No map-jump row here: room warping lives on the dev-only Room Graph (<c>~</c> › Room graph), backed by the
    /// safety-checked <c>ffxu_request_map_jump</c>.
    /// </summary>
    internal static class BuiltInRows
    {
        internal const string Game = "Game", Saves = "Saves", Show = "Show";
        private static readonly object PauseOwner = new object();
        private static bool _registered, _paused;

        /// <summary>The operations menu's own pause holds the game (its row).</summary>
        internal static bool Paused => _paused;

        internal static void Register()
        {
            if (_registered) return;
            _registered = true;
            OperationRows.Add(Game, "Speed", SpeedLabel, direction => StepSpeed(direction));
            OperationRows.Add(Game, "Pause", () => _paused ? "Paused" : "Running", _ => SetPaused(!_paused));
            OperationRows.Button(Game, "Step one update", "Step", Step);
            OperationRows.Button(Saves, "Save now", "Save", SaveNow);
            OperationRows.Button(Saves, "Load", "Open saves", Load);
            OperationRows.Toggle(Show, "FPS HUD", () => FpsHud.Visible, v => FpsHud.Visible = v);
            OperationRows.Toggle(Show, "State overlay", () => Overlay()?.CompactShown == true, v => Overlay()?.ShowCompact(v));
        }

        private static StateOverlay? Overlay() => GameHost.Instance != null ? GameHost.Instance.GetComponent<StateOverlay>() : null;

        /// <summary>The host goes away (its holds go with it): the Pause row starts again from Running.</summary>
        internal static void Forget() => _paused = false;

        private static string SpeedLabel()
        {
            var game = GameHost.Instance?.Game;
            return game == null ? SpeedRowText(1, 1) : SpeedRowText(game.Speed, game.RunningSpeed);
        }

        /// <summary>Asked and running differ by more than a rounding error: the clock did not take the ask.</summary>
        internal const double SpeedEpsilon = 1e-4;

        /// <summary>True when the clock (or <c>SetSpeed</c>'s return) is not the speed that was asked.</summary>
        internal static bool SpeedClamped(double asked, double running) =>
            !double.IsNaN(asked) && !double.IsNaN(running) && System.Math.Abs(asked - running) > SpeedEpsilon;

        /// <summary>The speed the row shows, and a step's base, while the clock is held below the ask.</summary>
        internal static double ShownSpeed(double asked, double running) => SpeedClamped(asked, running) ? running : asked;

        /// <summary>The row's label ("×1"), from the clock when that is below the ask.</summary>
        internal static string SpeedRowText(double asked, double running) =>
            UserSettings.SpeedNotices[UserSettings.SpeedIndex(ShownSpeed(asked, running))].Replace("Game speed ", "");

        /// <summary>A step starts from the clock while it is capped, else from the player's speed (not a mini-game's ×1).</summary>
        internal static double SpeedStepBase(double asked, double running, double playerBase, bool hasPlayer) =>
            SpeedClamped(asked, running) ? running : hasPlayer ? playerBase : asked;

        /// <summary>Whether the press stuck: neither <c>SetSpeed</c>'s return nor the clock differs from the ask.
        /// Native <c>set_speed</c> returns the ask and still stores it when a shared battle or a movie keeps the clock.</summary>
        internal static bool SpeedAccepted(double asked, double setReturn, double running) =>
            !SpeedClamped(asked, setReturn) && !SpeedClamped(asked, running);

        /// <summary>Shared battles force ×1; any other ceiling is a movie's cap.</summary>
        internal static string SpeedClampNotice(double running) =>
            System.Math.Abs(running - 1) <= SpeedEpsilon
                ? "Shared battles run at ×1."
                : "A movie runs at most at ×" + UserSettings.SpeedNumber(running) + ".";

        /// <summary>What a speed press does once <c>SetSpeed</c> has answered: persist only a speed the clock took,
        /// and put the previous ask back when the call stored one the clock refused.</summary>
        internal readonly struct SpeedPress
        {
            internal readonly bool Persist, Restore;
            internal readonly string Said;
            internal SpeedPress(bool persist, bool restore, string said)
            {
                Persist = persist;
                Restore = restore;
                Said = said;
            }
        }

        internal static SpeedPress DecideSpeedPress(double before, double baseSpeed, int direction, double setReturn,
            double storedAfter, double runningAfter)
        {
            int index = UserSettings.StepSpeed(baseSpeed, direction);
            double speed = UserSettings.Speeds[index];
            if (!SpeedAccepted(speed, setReturn, runningAfter))
                return new SpeedPress(false, System.Math.Abs(storedAfter - before) > SpeedEpsilon, SpeedClampNotice(runningAfter));
            return new SpeedPress(true, false, UserSettings.SpeedNotices[index] + ".");
        }

        private static void StepSpeed(int direction)
        {
            if (GameHost.Instance?.Game is not { } game) return;
            if (!game.IsRunning) { OperationRows.Say(GameStoppedRules.StoppedLabel + "."); return; }
            // lane B443: from the player's speed, not a mini-game's or a menu's ×1 hold — unless the clock itself
            // is capped (a shared battle at ×1, a movie's cap), which is not that hold
            var pause = Ui.Instance?.Pause;
            double before = game.Speed;
            bool hasPlayer = pause != null;
            double baseSpeed = SpeedStepBase(before, game.RunningSpeed, hasPlayer ? pause!.PlayerSpeed(game) : before, hasPlayer);
            int index = UserSettings.StepSpeed(baseSpeed, direction);
            double speed = UserSettings.Speeds[index];
            double setReturn = game.SetSpeed(speed);
            var decision = DecideSpeedPress(before, baseSpeed, direction, setReturn, game.Speed, game.RunningSpeed);
            if (!decision.Persist)
            {
                // set_speed keeps the ask even when the clock stays capped; a few presses would otherwise
                // come back as ×4 once the battle or the movie ends
                if (decision.Restore) game.SetSpeed(before);
                OperationRows.Say(decision.Said);
                return;
            }
            // saved as the PC menu's Game page saves it; a running cutscene skip leaves this speed alone (lane B215)
            pause?.Options?.SetSpeed(speed);
            pause?.NoteHandPickedSpeed();
            OperationRows.Say(decision.Said);
        }

        /// <summary>A refused hold is not a pause. The sentence is the game's reason, or a plain refusal.</summary>
        internal readonly struct PauseDecision
        {
            internal readonly bool Paused;
            internal readonly string Said;
            internal PauseDecision(bool paused, string said) { Paused = paused; Said = said; }
        }

        internal static PauseDecision PauseDecisionOf(bool on, bool refused, string? lastError)
        {
            if (refused)
            {
                string why = string.IsNullOrEmpty(lastError) ? "The game would not pause." : lastError;
                return new PauseDecision(false, why);
            }
            return new PauseDecision(on, on
                ? "The game is paused at its frame boundary; Step runs one update."
                : "The game runs.");
        }

        /// <summary>Step runs only while the game is paused or a hold is actually in force. A local flag the game
        /// refused is not enough: the battle keeps running, and Step would fail every press.</summary>
        internal static bool StepAllowed(bool gamePaused, bool pauseHeld) => gamePaused || pauseHeld;

        internal static void SetPaused(bool on)
        {
            if (GameHost.Instance is not { Started: true } host) return;
            if (host.GameStopped || host.Game is { IsRunning: false }) { OperationRows.Say(GameStoppedRules.StoppedLabel + "."); return; }
            host.HoldPause(PauseOwner, on, out bool refused);
            var decision = PauseDecisionOf(on, refused, host.Game?.LastError);
            _paused = decision.Paused;
            OperationRows.Say(decision.Said);
        }

        private static void Step()
        {
            if (GameHost.Instance is not { Game: { } game } host) return;
            if (!game.IsRunning) { OperationRows.Say(GameStoppedRules.StoppedLabel + "."); return; }
            // the host's holds (this row, the free camera), not this row's own flag: a shared battle refuses the hold
            // and the host takes it back, so the flag must not open Step on a game that is still running
            bool held = host.PauseHolds.Held || Cameras.CameraModes.Instance?.HoldsPause == true;
            if (!StepAllowed(game.IsPaused, held)) { OperationRows.Say("Pause first: Step runs one update of a paused game."); return; }
            OperationRows.Say(game.Step() ? $"Stepped from update {host.View.Current?.Update.ToString() ?? "?"}." : game.LastError);
        }

        private static void SaveNow()
        {
            if (GameHost.Instance?.Game is not { } game || Ui.Instance is not { } ui) return;
            if (!game.IsRunning) { OperationRows.Say(GameStoppedRules.SaveRefusalMessage); return; }
            // the save is packed at a native frame boundary: a held game never reaches one
            if (game.IsPaused) { OperationRows.Say("Saving needs the game running: let go of Pause (and leave the free camera) first."); return; }
            OperationRows.Say(ui.SaveNow(game));
        }

        private static void Load()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game } host || Ui.Instance is not { } ui) return;
            if (host.GameStopped || !game.IsRunning)
            {
                if (OperationsMenu.Instance is { } ops) ops.Close(host);
                ui.OpenStoppedSaves();
                return;
            }
            // a load is taken at a native frame boundary too: one picked while this menu's pause or the free camera holds
            // the game would wait unseen behind the Esc menu
            if (_paused || Cameras.CameraModes.Instance?.HoldsPause == true)
            { OperationRows.Say("Loading needs the game running: let go of Pause (and leave the free camera) first."); return; }
            if (OperationsMenu.Instance is { } menu) menu.Close(host);
            // the Esc menu's Saves page: the player picks the save
            ui.Pause.Open(host, game, false);
            if (ui.Pause.Blocking) ui.Pause.SelectHome(PauseView.HomeRow.Saves);
            else OperationRows.Say("The saves can't open here.");
        }
    }
}
