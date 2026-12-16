#nullable enable
using System;
using FFXU.Runtime.Field.ClickToMove;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.RoomMap
{
    internal sealed class MapDev
    {
        internal readonly MapOpenState Motion = new();
        internal bool Enabled, Dragging, Keyboard, Valid, Hover, ButtonHeld, SuppressDrag;
        internal float Switch, Pulse, Toast;
        internal Vector2 Cursor, Last;
        internal int Selection;
        internal WalkMeshNav? Nav;
        internal WalkRayHit Hit;
        internal readonly uint[] Kinds = new uint[WalkMesh.SwitchKinds];
        internal static bool Route(bool dev, bool open, bool pressed) => dev && open && pressed;
        internal bool CanLift(bool over) => Enabled && Motion.Current == MapOpenState.Phase.Open && over;
        internal static bool Pick(WalkMeshNav nav, Ray ray, out WalkRayHit hit) => nav.Raycast(ray, out hit, 0);
    }

    public sealed partial class MapView
    {
        private MapDev? _dev;
        internal MapDev? Drawer => _dev;
        private Vector3? _placed;
        private uint _placedUpdate;
        private int _placedRoom;
        private VisualElement _card = null!, _knob = null!, _track = null!, _ring = null!, _ghost = null!;
        private Label _readout = null!, _tip = null!, _coords = null!;
        private Label[] _rows = null!;
        private Vector3? _readPosition;
        private const float CardWidth = 256, CardHeight = 268;
        private Rect _dock;
        private static readonly Color Mint = new Color32(127, 243, 206, 255), Coral = new Color32(255, 110, 104, 255);

        private void BuildDrawer()
        {
            _dev = new MapDev();
            _card = Element(_chrome!, "map-dev");
            _card.style.width = CardWidth; _card.style.height = CardHeight;
            Text(_card, "map-kicker", "FIELD TOOLS");
            Text(_card, "map-dev-close", "×");
            _coords = Text(_card, "map-dev-coords", "");
            _rows = new Label[4];
            string[] titles = { "Drag to teleport", "Place player", "Copy position", "Copy room ID" };
            for (int i = 0; i < titles.Length; i++)
            {
                _rows[i] = Text(_card, "map-dev-row", titles[i]);
                if (i != 0) Text(_rows[i], "map-dev-action", i == 1 ? "AIM" : "COPY");
            }
            _track = Element(_rows[0], "map-dev-track");
            _knob = Element(_track, "map-dev-knob");
            _tip = Text(_card, "map-dev-tip", "");
            _ring = Element(_chrome!, "map-dev-ring");
            _ghost = new Image { image = _icons, uv = new Rect(0, 0, 1f / LegendKinds.Length, 1), pickingMode = PickingMode.Ignore };
            _ghost.AddToClassList("map-dev-ghost"); _ring.Add(_ghost);
            _readout = Text(_chrome!, "map-dev-readout", "");
        }

        private void ResetDrawer()
        {
            if (_dev == null) return;
            _dev.Motion.Reset(); _dev.Dragging = _dev.ButtonHeld = false;
            _readPosition = null; _dev.Nav = null; _dev.Pulse = _dev.Toast = 0;
            _card.style.display = _ring.style.display = _readout.style.display = DisplayStyle.None;
        }

        internal Vector2 DevSize => _pictureRect.size;
        internal Vector2 DevArrow => DevSize * .5f + Vector2.Scale(ArrowOnPanel ?? default, new Vector2(1, -1)) * (_pictureRect.height / _pictureH);
        internal Vector2 DevScreen(Vector2 at) => Vector2.Scale(at - DevSize * .5f, new Vector2(1, -1)) * (_pictureH / _pictureRect.height) + new Vector2(Screen.width, Screen.height) * .5f;
        internal bool DevHit(Vector2 point, out WalkRayHit hit)
        {
            hit = default;
            if (_dev?.Nav == null || _dock.Contains(point) || point.x < 0 || point.x >= DevSize.x || point.y < 0 || point.y >= DevSize.y - 44) return false;
            Vector2 uv = (point - DevSize * .5f) * (2 * Mathf.Tan(_picturePose.Fov * Mathf.Deg2Rad * .5f) / DevSize.y);
            var ray = new Ray(_picturePose.Eye, _picturePose.Rotation * new Vector3(uv.x, -uv.y, 1));
            return MapDev.Pick(_dev.Nav, ray, out hit);
        }

        private bool DeveloperInput(GameHost host, Keyboard? k, Gamepad? pad, bool focused, float dt, ref bool back)
        {
            bool toggle = focused && (FfxuKeys.Pressed(k, FfxuAction.DebugLauncher) || pad?.buttonNorth.wasPressedThisFrame == true);
            if (!toggle && _dev?.Motion.Active != true) return false;
            if (host.View.Current is not { } s || !s.World.PlayerControl || s.World.MapLoading || s.World.Map != _map ||
                s.Messages.Count != 0 || !HoldsPause || host.Game is not { IsPaused: true } game ||
                Media.MovieView.Instance?.PictureVisible == true || UI.Ui.Instance is { } ui &&
                (ui.OwnedSaveKind != 0 || ui.SavesPageOpen || ui.Shop is { Open: true } || ui.NameEntry is { Open: true } || ui.Cloister is { OfferVisible: true }))
            { ResetDrawer(); return false; }
            if (_dev == null) BuildDrawer();
            var d = _dev!;
            if (MapDev.Route(BuildFlavor.IsDev, _state.Current == MapOpenState.Phase.Open, toggle))
            {
                d.Motion.Toggle(); d.Dragging = false; d.Toast = d.Pulse = 0;
                if (d.Motion.HoldsGame)
                {
                    // Dock on the side away from the arrow. Never chase the pointer during a drag.
                    _dock = new Rect(DevArrow.x < DevSize.x * .5f ? DevSize.x - CardWidth - 20 : 20,
                        Mathf.Max(122, (DevSize.y - CardHeight) * .5f), CardWidth, CardHeight);
                    if (_data?.Walk is { } mesh && game.ReadWalkKindMap(d.Kinds))
                    {
                        d.Nav ??= new WalkMeshNav(mesh);
                        d.Nav.SetKindMap(d.Kinds);
                    }
                    _card.style.display = DisplayStyle.Flex;
                }
            }
            var mouse = Mouse.current;
            bool cancel = back && (k?.escapeKey.wasPressedThisFrame == true || pad?.buttonEast.wasPressedThisFrame == true);
            if (cancel) back = false;
            if (d.Dragging && (mouse?.rightButton.wasPressedThisFrame == true || cancel)) d.SuppressDrag = true;
            if (mouse?.leftButton.isPressed != true && mouse?.rightButton.isPressed != true) d.SuppressDrag = false;
            if (!focused || cancel || d.SuppressDrag)
            {
                if (!d.Dragging && cancel) d.Motion.Close();
                d.Dragging = false;
            }
            if (back) return true;
            d.Motion.Advance(dt);
            if (!d.Motion.Active) { ResetDrawer(); return true; }
            Vector2 screen = mouse?.position.ReadValue() ?? default;
            Vector2 pointer = RuntimePanelUtils.ScreenToPanel(_root!.panel, new Vector2(screen.x, Screen.height - screen.y)) - _chrome!.worldBound.position;
            bool down = mouse?.leftButton.wasPressedThisFrame == true;
            bool held = mouse?.leftButton.isPressed == true;
            if (!held) d.ButtonHeld = false;
            bool over = _dock.Contains(pointer);
            bool take = d.SuppressDrag || d.ButtonHeld || d.Dragging || over || !focused || cancel || toggle || d.Motion.Current != MapOpenState.Phase.Open;
            d.Hover = !over && ArrowOnPanel.HasValue && d.CanLift((pointer - DevArrow).sqrMagnitude <= 24 * 24);
            bool confirm = k?.enterKey.wasPressedThisFrame == true || pad?.buttonSouth.wasPressedThisFrame == true;
            if (focused && !cancel && !toggle && !d.SuppressDrag && d.Motion.Current == MapOpenState.Phase.Open)
            {
                if (!d.Dragging)
                {
                    if (k?.upArrowKey.wasPressedThisFrame == true || pad?.dpad.up.wasPressedThisFrame == true) d.Selection = (d.Selection + 3) % 4;
                    if (k?.downArrowKey.wasPressedThisFrame == true || pad?.dpad.down.wasPressedThisFrame == true) d.Selection = (d.Selection + 1) % 4;
                    if (down && over)
                    {
                        d.ButtonHeld = true;
                        if (pointer.y < _dock.y + 42 && pointer.x > _dock.xMax - 46) d.Motion.Close();
                    }
                    for (int i = 0; i < 4; i++)
                        if (over && _rows[i].worldBound.Contains(pointer + _chrome.worldBound.position) && (down || pointer != d.Last))
                        { d.Selection = i; confirm |= down; }
                    if (confirm && d.Motion.HoldsGame)
                    {
                        if (d.Selection == 0) d.Enabled = !d.Enabled;
                        else if (d.Selection == 1 && d.CanLift(d.Nav != null))
                        {
                            d.Keyboard = d.Dragging = true; d.Cursor = DevArrow; d.Pulse = d.Toast = 0;
                        }
                        else if (d.Selection >= 2)
                        {
                            GUIUtility.systemCopyBuffer = d.Selection == 2 ? FormattableString.Invariant($"{_player.x:F2}, {-_player.y:F2}, {_player.z:F2}") : _map.ToString();
                            d.Toast = 1.2f; _tip.text = d.Selection == 2 ? "Position copied" : "Room ID copied";
                        }
                    }
                    else if (down && d.Hover && d.Nav != null)
                    {
                        d.Keyboard = false; d.Dragging = true; d.Cursor = pointer; d.Pulse = d.Toast = 0;
                    }
                    if (d.Dragging) { d.Valid = DevHit(d.Cursor, out d.Hit); take = true; }
                }
                else
                {
                    bool fine = k?.shiftKey.isPressed == true || pad?.leftShoulder.isPressed == true;
                    Vector2 delta = pointer - d.Last;
                    if (d.Keyboard)
                    {
                        var move = pad?.leftStick.ReadValue() ?? default;
                        if (pad != null) move += pad.dpad.ReadValue();
                        if (k != null) move += new Vector2(k.rightArrowKey.ReadValue() - k.leftArrowKey.ReadValue(), k.upArrowKey.ReadValue() - k.downArrowKey.ReadValue());
                        delta = Vector2.ClampMagnitude(new Vector2(move.x, -move.y), 1) * (dt * 390);
                    }
                    d.Cursor += delta * (fine ? .15f : 1);
                    if (d.Keyboard) d.Cursor = Vector2.Max(Vector2.zero, Vector2.Min(d.Cursor, DevSize - new Vector2(1, 45)));
                    d.Valid = DevHit(d.Cursor, out d.Hit);
                    if (d.Keyboard ? confirm : !held)
                    {
                        d.Dragging = false;
                        d.Valid = d.Valid && (d.Keyboard || mouse?.leftButton.wasReleasedThisFrame == true && !over && _pictureRect.Contains(pointer + _pictureRect.position))
                            && game.PlaceOnMap(_map, d.Hit.Triangle, d.Hit.Point.x, d.Hit.Point.z);
                        if (d.Valid)
                        {
                            _placed = _player = d.Hit.Point; _placedUpdate = s.Update; _placedRoom = _map;
                        }
                        d.Pulse = .7f; d.Toast = 1.2f; _tip.text = d.Valid ? "Player moved" : "Drop refused";
                    }
                }
            }
            d.Last = pointer;
            DrawDrawer(d, dt);
            return take;
        }

        private void DrawDrawer(MapDev d, float dt)
        {
            float e = d.Motion.Eased;
            _card.style.left = _dock.x + (1 - e) * (_dock.x == 20 ? -100 : 100);
            _card.style.top = _dock.y; _card.style.opacity = e;
            d.Switch = Mathf.MoveTowards(d.Switch, d.Enabled ? 1 : 0, dt * 6);
            _knob.style.left = 3 + 18 * MapOpenState.Ease(d.Switch);
            _track.EnableInClassList("on", d.Enabled);
            for (int i = 0; i < _rows.Length; i++) _rows[i].EnableInClassList("chosen", i == d.Selection);
            _rows[1].style.opacity = d.Enabled && d.Nav != null ? 1 : .42f;
            if (_readPosition != _player)
            {
                _readPosition = _player;
                _coords.text = $"#{_map}    X {_player.x:F1}   Y {-_player.y:F1}   Z {_player.z:F1}";
            }
            d.Toast = Mathf.Max(0, d.Toast - dt); d.Pulse = Mathf.Max(0, d.Pulse - dt);
            if (d.Toast == 0) _tip.text = d.Dragging ? d.Keyboard ? "Move   •   A / Enter to drop   •   B back" : "Shift / LB   Fine     Esc / B   Cancel" : d.Nav == null ? "No walk mesh" : d.Enabled ? "Drag the gold arrow or choose Place" : "Up / Down     Enter / A   Select";
            bool ring = d.Dragging || d.Pulse > 0 || d.Hover;
            _ring.style.display = ring ? DisplayStyle.Flex : DisplayStyle.None;
            _readout.style.display = d.Dragging ? DisplayStyle.Flex : DisplayStyle.None;
            if (!ring) return;
            bool hover = !d.Dragging && d.Pulse == 0;
            var at = hover ? DevArrow : d.Cursor;
            float r = d.Pulse > 0 ? 19 + 24 * (1 - d.Pulse / .7f) : 20;
            var c = hover || d.Valid ? Mint : Coral;
            _ring.style.borderLeftColor = _ring.style.borderRightColor = _ring.style.borderTopColor = _ring.style.borderBottomColor = c;
            _ring.style.width = _ring.style.height = 2 * r;
            _ring.style.left = at.x - r; _ring.style.top = at.y - r;
            _ring.style.opacity = d.Pulse > 0 ? d.Pulse / .7f : e;
            _ghost.style.display = d.Dragging ? DisplayStyle.Flex : DisplayStyle.None;
            if (!d.Dragging) return;
            _readout.style.left = Mathf.Clamp(at.x - 116, 8, DevSize.x - 240);
            _readout.style.top = at.y < 84 ? at.y + 32 : at.y - 74;
            _readout.style.color = c;
            var p = d.Hit.Point;
            _readout.text = d.Valid ? $"X {p.x:F1}    Y {-p.y:F1}    Z {p.z:F1}" : "No walkable floor";
        }
    }
}
