// FFXU (lane B587, airship-game-menu-mouse): mouse on the game's own airship top menu (List / Input / Search, room 382
// hiku21, script hiku2100 worker 9). The menu is three 2D overlay layers (4, 5, 6), not one of FFXU's windows, so the
// shared cursor-menus path (MenuList) cannot see its rows: the rows are hit-tested here from the layers' art bands,
// mapped to the screen exactly as MapLayers draws them (UiOverlayViewX across, the layer window down). The game's own
// cursor (the script's v7, read by ffxu_completion_navmap_cursor) is walked to the hovered row with the game's Up/Down
// taps (its own cursor sound, once a walk, as B476), a left click picks through the game's Confirm once the cursor is on
// the clicked row, and a right click is the game's Cancel. Lane menu-instant-select: a click the cursor has not reached
// yet is one selection of the game's (GameMenuJump) instead of a walk and a Confirm.
#nullable enable
using System;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.AirshipMap
{
    /// <summary>The script's top-menu cursor (hiku2100's v7 and v16), from <c>ffxu_completion_navmap_cursor</c>.</summary>
    internal readonly struct NavMapCursorRead
    {
        public readonly bool Active;
        public readonly int Row, LastRow;

        public NavMapCursorRead(bool active, int row, int lastRow)
        {
            Active = active; Row = row; LastRow = lastRow;
        }

        /// <summary>The native record (u32 active, i32 row, i32 last row); a short or inactive record reads inactive.</summary>
        public static NavMapCursorRead Parse(int[]? record)
        {
            if (record == null || record.Length < 3 || record[0] == 0) return default;
            int row = record[1], last = record[2];
            if (row < 0 || last < 0 || row > last) return default;
            return new NavMapCursorRead(true, row, last);
        }
    }

    /// <summary>What the top menu asks of the game this frame: one tap (0: none) and whether it sounds.</summary>
    internal readonly struct TopMenuAction
    {
        public readonly int TapScan;
        public readonly bool Quiet;
        private readonly int _trigger;
        /// <summary>The row to select and confirm (<see cref="GameMenuJump.Trigger"/>), -1 for none.</summary>
        public int TriggerRow => _trigger - 1;

        public TopMenuAction(int tapScan, bool quiet, int triggerRow = -1)
        {
            TapScan = tapScan; Quiet = quiet; _trigger = triggerRow + 1;
        }
    }

    /// <summary>
    /// Lane B587: the pure part of the airship top menu's mouse support: where its rows are, whether it is up, and the
    /// taps a hover, a left click and a right click make. The host (<see cref="NavMapTopMenuMouseHost"/>) feeds it.
    /// </summary>
    internal sealed class NavMapTopMenuMouse
    {
        /// <summary>The menu's three rows: overlay layers 4 (List), 5 (Input) and 6 (Search), the same in hiku21..30.</summary>
        internal const int FirstRowLayer = 4, Rows = 3;
        /// <summary>The Input and Search sub-screens' layers: while either shows, the top menu is not the screen.</summary>
        internal const int InputLayer = 26, SearchLayer = 27;

        /// <summary>The rows' art band in the layer's PS2 pixels (0..512 across, 0..448 down): layers 4-6 measured from
        /// hiku21's layer bounds (x -3.6..143.5; y 102.4-135.0, 135.0-167.7, 167.7-200.3).</summary>
        internal const float BandLeft = -3.6f, BandRight = 143.5f, BandTop = 102.4f, RowHeight = 32.633f;

        /// <summary>How long a clicked row waits for the cursor to reach it before the click is dropped.</summary>
        internal const double ClickWaitSeconds = 1.5;

        private static readonly Vector2 NoPointer = new Vector2(float.NaN, float.NaN);

        private int _target = -1, _pendingPick = -1, _hovered = -1;
        private double _pickSince;
        /// <summary>The selection for this click was refused: the cursor walks there.</summary>
        private bool _walkPick;
        private Vector2 _lastPointer = NoPointer;
        private UI.CursorWalk _walk;

        /// <summary>The hovered row the cursor walks to (-1: none).</summary>
        internal int Target => _target;
        /// <summary>The clicked row that is picked once the cursor is on it (-1: none).</summary>
        internal int PendingPick => _pendingPick;

        /// <summary>
        /// The art pixel row <paramref name="py"/> (0..448) as a view y from the top, for a view
        /// <paramref name="viewHeight"/> high: <see cref="MapLayers.LayerToNdc"/> with the UI overlay's layer window
        /// (no offset, scale <see cref="Viewport.LayerScaleY"/>).
        /// </summary>
        internal static float ViewY(float py, float viewHeight, float windowAspect)
        {
            float sy = Viewport.LayerScaleY(Viewport.For(windowAspect));
            float ndc = -(py - 224f) / 224f * sy;
            return (1f - ndc) * 0.5f * viewHeight;
        }

        /// <summary>
        /// The row under <paramref name="point"/> (view pixels, origin top left) in a view <paramref name="view"/> big,
        /// the overlay drawn with <paramref name="scaleX"/> and docked left when <paramref name="docked"/>; -1 off the rows.
        /// </summary>
        internal static int RowAt(Vector2 point, Vector2 view, float windowAspect, float scaleX, bool docked)
        {
            if (view.x <= 0f || view.y <= 0f) return -1;
            float left = MapLayers.UiOverlayViewX(BandLeft, view.x, windowAspect, scaleX, docked);
            float right = MapLayers.UiOverlayViewX(BandRight, view.x, windowAspect, scaleX, docked);
            if (point.x < Mathf.Min(left, right) || point.x > Mathf.Max(left, right)) return -1;
            for (int r = 0; r < Rows; r++)
            {
                float top = ViewY(BandTop + r * RowHeight, view.y, windowAspect);
                float bottom = ViewY(BandTop + (r + 1) * RowHeight, view.y, windowAspect);
                if (point.y >= top && point.y < bottom) return r;
            }
            return -1;
        }

        /// <summary>
        /// Whether the game shows its airship top menu: the NavMap room, its three row layers on, neither the
        /// destination list (10..12), the travel question (29) nor the Input/Search screens (26, 27), and the script's
        /// cursor on a three-row menu.
        /// </summary>
        internal static bool IsTopMenu(Snapshot? s, NavMapCursorRead cursor)
        {
            if (s == null || s.World.Map != AirshipMapData.NavMapRoom || s.World.MapChange || s.World.SceneLoading) return false;
            if (!cursor.Active || cursor.LastRow != Rows - 1) return false;
            return LayersShowMenu(s);
        }

        /// <summary>The layer half of <see cref="IsTopMenu"/> (no cursor read is made unless it holds).</summary>
        internal static bool LayersShowMenu(Snapshot s)
        {
            if (s.World.Map != AirshipMapData.NavMapRoom) return false;
            for (int i = 0; i < Rows; i++)
                if (!AirshipMapBoardHost.LayerShown(s, FirstRowLayer + i)) return false;
            for (int id = AirshipMapBoardHost.ListLayerFirst; id <= AirshipMapBoardHost.ListLayerLast; id++)
                if (AirshipMapBoardHost.LayerShown(s, id)) return false;
            return !AirshipMapBoardHost.LayerShown(s, AirshipMapBoardHost.AskLayer)
                && !AirshipMapBoardHost.LayerShown(s, InputLayer) && !AirshipMapBoardHost.LayerShown(s, SearchLayer);
        }

        /// <summary>One of the game's own screens under the top menu is up on map 382 (its list, Input, Search or its
        /// yes/no ask): the mouse's Back there is the game's Cancel too (live run 2026-12-21, "Airship map: game").</summary>
        internal static bool SubScreenShown(Snapshot s)
        {
            if (s.World.Map != AirshipMapData.NavMapRoom) return false;
            for (int id = AirshipMapBoardHost.ListLayerFirst; id <= AirshipMapBoardHost.ListLayerLast; id++)
                if (AirshipMapBoardHost.LayerShown(s, id)) return true;
            return AirshipMapBoardHost.LayerShown(s, AirshipMapBoardHost.AskLayer)
                || AirshipMapBoardHost.LayerShown(s, InputLayer) || AirshipMapBoardHost.LayerShown(s, SearchLayer);
        }

        /// <summary>The pointer's row and right click after the panels above the game (plugin windows, toasts, the bug
        /// report, the FPS HUD; B586's <c>PointerOverHigherPanel</c>) take theirs: over one, no row and no Back.</summary>
        internal static (int Row, bool Back) PointerUnlessCovered(int row, bool back, bool covered) =>
            covered ? (-1, false) : (row, back);

        /// <summary>The tap that moves the cursor from <paramref name="row"/> one step towards <paramref name="target"/>
        /// the short way round the wrapping list (Down on a tie); 0 when it is there.</summary>
        internal static int StepScan(int row, int target, int rows = Rows)
        {
            if (row == target || rows <= 1) return 0;
            int forward = ((target - row) % rows + rows) % rows;
            return forward * 2 <= rows ? NavMapLockStep.DownScan : NavMapLockStep.UpScan;
        }

        /// <summary>Forgets the hover target and any waiting click (off the menu, or the player took the keys).</summary>
        internal void Reset()
        {
            _target = -1;
            _pendingPick = -1;
            _hovered = -1;
            _lastPointer = NoPointer;
        }

        /// <summary>
        /// The pointer is at <paramref name="point"/> over <paramref name="row"/> this frame: a move is a
        /// <see cref="Hover"/>. The first frame on the menu (after <see cref="Reset"/>) only notes where the pointer
        /// rests: a menu that opens under a still pointer keeps the game's cursor where the game put it (review B587).
        /// </summary>
        internal void Pointer(Vector2 point, int row)
        {
            bool seen = !float.IsNaN(_lastPointer.x);
            bool moved = seen && point != _lastPointer;
            _lastPointer = point;
            if (moved) Hover(row);
        }

        /// <summary>
        /// The pointer is over <paramref name="row"/> (-1: off the rows). Only moving onto another row starts a walk: a
        /// pointer resting on a row never pulls the cursor back from the keys.
        /// </summary>
        internal void Hover(int row)
        {
            if (row == _hovered) return;
            _hovered = row;
            if (row < 0) return;
            _target = row;
            _walk.Begin();
        }

        /// <summary>A left click on <paramref name="row"/>: it is picked as soon as the cursor is there.</summary>
        internal void Click(int row, double now)
        {
            if (row < 0) return;
            Hover(row);
            if (_target != row) { _target = row; _walk.Begin(); }
            _pendingPick = row;
            _walkPick = false;
            _pickSince = now;
        }

        /// <summary>
        /// One frame on the top menu: the cursor's <paramref name="row"/>, whether the input takes a tap now
        /// (<paramref name="keysFree"/>), and a right click (<paramref name="back"/>). Cancel wins, then a pick on the
        /// clicked row, then one step of the walk to the hovered row. <paramref name="jump"/>: how a selection stands.
        /// </summary>
        internal TopMenuAction Tick(int row, bool keysFree, bool back, double now, MenuJumpState jump = MenuJumpState.Unavailable)
        {
            if (jump == MenuJumpState.Pending) return default; // the game is at it: no key in between
            if (jump == MenuJumpState.Done) { _pendingPick = -1; _target = -1; return default; }
            if (jump == MenuJumpState.Refused) _walkPick = true; // this click goes on with the keys
            _walk.Observe(row);
            if (back)
            {
                Reset();
                return new TopMenuAction(NavMapBoardFlow.CancelScan, false);
            }
            if (_pendingPick >= 0 && now - _pickSince > ClickWaitSeconds) _pendingPick = -1;
            if (_pendingPick >= 0 && row == _pendingPick)
            {
                if (!keysFree) return default;
                _pendingPick = -1;
                _target = -1;
                return new TopMenuAction(NavMapBoardFlow.ConfirmScan, false);
            }
            if (_pendingPick >= 0 && !_walkPick && jump == MenuJumpState.Free && keysFree)
            {
                return new TopMenuAction(0, false, _pendingPick);
            }
            if (_target < 0) return default;
            if (row == _target) { _target = -1; return default; } // there: the walk is done
            if (!keysFree) return default;
            int scan = StepScan(row, _target);
            return scan == 0 ? default : new TopMenuAction(scan, _walk.Quiet(true));
        }
    }
}
