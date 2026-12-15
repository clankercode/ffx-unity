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
            OperationRows.Add(Game, "Speed", () => UserSettings.SpeedNotices[UserSettings.SpeedIndex(GameHost.Instance?.Game?.Speed ?? 1)].Replace("Game speed ", ""),
                direction => StepSpeed(direction));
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

        private static void StepSpeed(int direction)
        {
            if (GameHost.Instance?.Game is not { } game) return;
            if (!game.IsRunning) { OperationRows.Say(GameStoppedRules.StoppedLabel + "."); return; }
            // lane B443: from the player's speed, not a mini-game's or a menu's ×1 hold
            var pause = Ui.Instance?.Pause;
            int index = UserSettings.StepSpeed(pause != null ? pause.PlayerSpeed(game) : game.Speed, direction);
            double speed = UserSettings.Speeds[index];
            game.SetSpeed(speed);
            // saved as the PC menu's Game page saves it; a running cutscene skip leaves this speed alone (lane B215)
            pause?.Options?.SetSpeed(speed);
            pause?.NoteHandPickedSpeed();
            OperationRows.Say(UserSettings.SpeedNotices[index] + ".");
        }

        internal static void SetPaused(bool on)
        {
            if (GameHost.Instance is not { Started: true } host) return;
            if (host.GameStopped || host.Game is { IsRunning: false }) { OperationRows.Say(GameStoppedRules.StoppedLabel + "."); return; }
            host.HoldPause(PauseOwner, on);
            _paused = on;
            OperationRows.Say(on ? "The game is paused at its frame boundary; Step runs one update." : "The game runs.");
        }

        private static void Step()
        {
            if (GameHost.Instance?.Game is not { } game) return;
            if (!game.IsRunning) { OperationRows.Say(GameStoppedRules.StoppedLabel + "."); return; }
            if (!game.IsPaused && !_paused && Cameras.CameraModes.Instance?.HoldsPause != true) { OperationRows.Say("Pause first: Step runs one update of a paused game."); return; }
            OperationRows.Say(game.Step() ? $"Stepped from update {GameHost.Instance.View.Current?.Update.ToString() ?? "?"}." : game.LastError);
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
