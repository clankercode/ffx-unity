// FFXU (lane B587, airship-game-menu-mouse): the live host of NavMapTopMenuMouse. Each frame on the airship's NavMap
// (map 382) it checks the game's top menu is the screen (its row layers 4-6 alone, then the script's cursor read), hit
// tests the pointer against the rows, and sends the one tap the pure class asks for through the game's own input:
// Up/Down to walk the cursor (its sound once a walk, B476), Confirm (0x1c) for a click on the cursor's row and Cancel
// (0x2d, X) for a right click or the mouse's back button (PcMenuRouting.MouseBackPressed, the one rule). The menu's
// state is never written. While the menu is up, the game does not see the left/right press (GameInput hook).
#nullable enable
using System;
using FFXU.Api;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime.AirshipMap
{
    [DefaultExecutionOrder(1130)]
    internal sealed class NavMapTopMenuMouseHost : MonoBehaviour
    {
        /// <summary>The game's top menu was the screen at the last update (the hint shows on it).</summary>
        internal static bool OnTopMenu { get; private set; }

        /// <summary>The cursor read (tests swap it); null reads inactive.</summary>
        internal static Func<NavMapCursorRead>? CursorReader = ReadGame;

        private static readonly int[] CursorRecord = new int[3];

        internal static NavMapCursorRead ReadGame()
        {
            if (GameHost.Instance is not { Started: true, Game: { } game }) return default;
            return game.CompletionNavMapCursor(CursorRecord) ? NavMapCursorRead.Parse(CursorRecord) : default;
        }

        private readonly NavMapTopMenuMouse _menu = new NavMapTopMenuMouse();
        private Vector2 _lastPointer = new Vector2(float.NaN, float.NaN);
        private int _lastRowLogged = -2;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install() => new GameObject("NavMap top menu mouse").AddComponent<NavMapTopMenuMouseHost>();

        private void Awake() => GameInput.BeforeMousePoll += OnBeforeMousePoll;

        private void OnDestroy()
        {
            GameInput.BeforeMousePoll -= OnBeforeMousePoll;
            OnTopMenu = false;
        }

        /// <summary>The menu's clicks are ours: the game never sees the left or right press while it is up.</summary>
        private static void OnBeforeMousePoll()
        {
            if (!OnTopMenu) return;
            var mouse = Mouse.current;
            if (mouse == null) return;
            if (mouse.leftButton.wasPressedThisFrame) GameInput.WithholdMouseButton(0);
            if (mouse.rightButton.wasPressedThisFrame) GameInput.WithholdMouseButton(1);
        }

        /// <summary>Whether nothing of FFXU's covers the game's menu or holds the input this frame.</summary>
        private static bool Free(GameHost host)
        {
            if (!host.Focused || host.Captured || BugReports.Active || FfxuKeys.TextFieldFocused()) return false;
            if (Ui.Instance?.Pause is { Blocking: true }) return false;
            if (AirshipMapBoardHost.Instance is { } board && board.Flow.Phase != BoardPhase.Off) return false;
            return !PcMenuRouting.Claimed;
        }

        private void Update()
        {
            if (GameHost.Instance is not { Started: true } host) { Leave(); return; }
            var s = host.View.Current;
            if (s == null || s.World.Map != AirshipMapData.NavMapRoom || !NavMapTopMenuMouse.LayersShowMenu(s) || !Free(host))
            {
                Leave();
                return;
            }
            var read = CursorReader?.Invoke() ?? default;
            if (!NavMapTopMenuMouse.IsTopMenu(s, read)) { Leave(); return; }
            OnTopMenu = true;

            double now = Time.realtimeSinceStartupAsDouble;
            var mouse = Mouse.current;
            int row = -1;
            bool back = false;
            if (mouse != null)
            {
                Vector2 sp = mouse.position.ReadValue();
                var p = new Vector2(sp.x, Screen.height - sp.y);
                float aspect = MessageView.CurrentWindowAspect();
                row = NavMapTopMenuMouse.RowAt(p, new Vector2(Screen.width, Screen.height), aspect,
                    MapLayers.UiOverlayScaleX, MapLayers.UiOverlayLeftDocked);
                bool moved = p != _lastPointer;
                _lastPointer = p;
                if (moved) _menu.Hover(row);
                if (mouse.leftButton.wasPressedThisFrame && row >= 0) _menu.Click(row, now);
                back = PcMenuRouting.MouseBackPressed(mouse);
            }
            bool keysFree = AirshipMapBoardHost.KeysFree(host.Input, now)
                && !host.Input.IsScanTapBusy(NavMapBoardFlow.ConfirmScan, now)
                && !host.Input.IsScanTapBusy(NavMapBoardFlow.CancelScan, now);
            var a = _menu.Tick(read.Row, keysFree, back, now);
            if (a.TapScan == NavMapLockStep.UpScan || a.TapScan == NavMapLockStep.DownScan)
                host.TapUpdatesIfIdle(a.TapScan, 2, a.Quiet);
            else if (a.TapScan != 0)
                host.TapUpdates(a.TapScan, 2);
            if (a.TapScan != 0 && row != _lastRowLogged)
            {
                _lastRowLogged = row;
                Debug.Log("ffx airship top menu mouse: row=" + read.Row + " pointer=" + row + " tap=0x" + a.TapScan.ToString("x2"));
            }
        }

        private void Leave()
        {
            if (!OnTopMenu) return;
            OnTopMenu = false;
            _menu.Reset();
            _lastPointer = new Vector2(float.NaN, float.NaN);
        }
    }
}
