#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B111 (pause-info): the Esc menu's left rail under the wordmark (lane B453: under the breadcrumb): the room's map (a still <see cref="MapView"/>
    /// draws once at each open) and two lines under it: where the player is, and the play time with the last save.
    /// Absolute in the rail, so the Settings categories keep their place; off screen on the Settings page. Filled by an
    /// open only: nothing here runs while the menu is shut.
    /// </summary>
    internal sealed class PauseInfoView
    {
        /// <summary>The map's box, across the rail: five wide for three tall, as the owner's sketch has it.</summary>
        private const float MapAspect = 5f / 3f, RetrySeconds = .5f;
        private const int Retries = 12;
        /// <summary>A space a line does not break at.</summary>
        private const char Kept = '\u00A0';
        private readonly VisualElement _rail, _block, _frame;
        private readonly VisualElement _wordmark;
        private readonly Label _place, _info;
        private readonly Image _picture;
        private readonly Func<int, int, Texture?>? _draw;
        private bool _pending, _waiting, _hidden, _asksDone;
        private int _retries, _drawnWidth, _drawnHeight, _drawnFogRevision = -1;
        private int _placedWindowW = -1, _placedWindowH = -1, _placeChecks;
        private float _drawnScale, _placedScale = -1f;
        private string _level = "", _drawnIn = "\0";
        private double _nextTry, _nextClosedRead;
        /// <summary>Lane B129 review: the lines the shut rail is laid out with (place, and the info line's length).</summary>
        private string _closedPlace = "\0";
        private int _closedInfoLength = -1;
        /// <summary>Lane B129 review: bumped whenever the shut rail's lines were laid out anew, so the room map re-measures
        /// the still it keeps (<see cref="RoomMap.MapView.StillLayout"/>).</summary>
        internal int LayoutRevision { get; private set; }
        /// <summary>For the checks: the last still's own main-thread time, in ms.</summary>
        internal double DrawMs { get; private set; }
        /// <summary>
        /// For the checks: the box's hold during that draw, in ms (lane B140: the kernel's account of the time the player's
        /// threads were kept off the processors, <c>BoxHold</c>), which is in <see cref="DrawMs"/> and is not the still's work.
        /// </summary>
        internal double DrawHoldMs { get; private set; }
        /// <summary>For the checks: the still drawn at the last open (its pixel size), or null.</summary>
        internal Texture? Map { get; private set; }
        /// <summary>For the checks: the texture the picture shows now: null when it shows none, and when the one it was
        /// given is gone (a destroyed object reads as null).</summary>
        internal Texture? Picture => _picture.image;
        /// <summary>For the checks: the picture was given a still and that is gone now, so what it draws is not the
        /// room's map (lane B471: the owner's white box).</summary>
        internal bool PictureLost => Map is { } given && _picture.image == null;
        /// <summary>For the checks: the map's box where the panel has it, in panel units (screen pixels: times
        /// <see cref="Ui.PanelScale"/>).</summary>
        internal Rect MapWorldBounds => _frame.worldBound;
        /// <summary>For the checks: whether anything is drawn where the picture is (false while <see cref="LivePicture"/>
        /// hid it, its texture being gone).</summary>
        internal bool PictureVisible => _picture.resolvedStyle.visibility != Visibility.Hidden;

        internal PauseInfoView(VisualElement rail, VisualElement wordmark, Func<int, int, Texture?>? draw)
        {
            _rail = rail; _wordmark = wordmark; _draw = draw;
            _block = new VisualElement { name = "pc-info", pickingMode = PickingMode.Ignore };
            _block.AddToClassList("pc-info");
            _block.usageHints = UsageHints.DynamicTransform;
            _frame = new VisualElement { name = "pc-info-map", pickingMode = PickingMode.Ignore };
            _frame.AddToClassList("pc-info-map");
            _picture = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            _picture.AddToClassList("pc-info-picture");
            _frame.Add(_picture);
            _block.Add(_frame);
            _place = Line("pc-info-place");
            _info = Line("");
            // Lane B129: reserve each label's single-line height before the first open so StillSize() matches the
            // flex-shrunk frame size at high UI scales (e.g. 1.25x) even before Show() populates the text.
            _place.text = Kept.ToString();
            _info.text = Kept.ToString();
            rail.Add(_block);
        }

        /// <summary>
        /// The still's pixel size for the frame as laid out now: the frame's own when it is shown; else the shape it will
        /// have (the block's width, five wide for three tall), so that a still can be made for it before the first open.
        /// (0, 0) before the rail is laid out.
        /// </summary>
        internal (int Width, int Height) StillSize()
        {
            var box = _frame.resolvedStyle.display != DisplayStyle.None ? _frame.layout : Rect.zero;
            if (box.width < 8 || box.height < 8)
            {
                float width = _block.layout.width;
                if (float.IsNaN(width) || width < 8) return (0, 0);
                box = new Rect(0, 0, width, Mathf.Max(width / MapAspect, 24));
            }
            float scale = Ui.Instance?.PanelScale ?? 1f;
            return (Even(box.width * scale), Even(box.height * scale));
        }

        /// <summary>A line under the map: the rail's own style, and the one that tells the lines apart.</summary>
        private Label Line(string style)
        {
            var label = Ui.Label(_block);
            label.AddToClassList("pc-info-line");
            if (style.Length != 0) label.AddToClassList(style);
            return label;
        }

        /// <summary>For the checks: the rail's lines as shown.</summary>
        internal string Text => _place.text + "\n" + _info.text;
        /// <summary>For the checks: the map's box on screen, and whether it is shown.</summary>
        internal Rect MapBounds => _frame.layout;
        internal bool MapShown => _frame.resolvedStyle.display != DisplayStyle.None;

        /// <summary>
        /// At each open: the lines, whether there is a map, and where the block sits in the rail (the window may have been
        /// resized, the UI scale changed). The map itself waits for <see cref="Tick"/>: its frame has a size only once the
        /// open frame's layout has run.
        /// </summary>
        internal void Show(PlaceText info, bool options)
        {
            Lines(info);
            Ui.Show(_frame, info.HasMap);
            Map = null;
            DrawMs = 0;
            DrawHoldMs = 0;
            _pending = info.HasMap;
            _level = info.Level;
            _retries = 0; _nextTry = 0; _asksDone = false;
            if (!info.HasMap || info.Level != _drawnIn || _picture.image == null)
                LivePicture.Show(_picture, null); // in the same room the last still stays until this open's is drawn: no empty frame
            _hidden = options;
            if (!options)
            {
                Place();
                _placedWindowW = Screen.width; _placedWindowH = Screen.height;
                _placedScale = Ui.Instance?.PanelScale ?? 1f;
                _placeChecks = 0;
            }
            OptionsPanel.Move(_block, !options);
        }

        /// <summary>
        /// Lane B129: keeps the off-screen rail block and map frame laid out whenever the window size or UI scale
        /// changes while the Esc menu is closed, so <see cref="StillSize"/> reflects the real flex-shrunk frame size
        /// before the next open and <see cref="Show"/> makes no layout changes on the open frame. Three compares when
        /// unchanged (zero allocations).
        /// </summary>
        internal void SyncClosedLayout(Func<PlaceText>? read = null)
        {
            int w = Screen.width, h = Screen.height;
            float scale = Ui.Instance?.PanelScale ?? 1f;
            bool changed = w != _placedWindowW || h != _placedWindowH || Mathf.Abs(scale - _placedScale) >= 1e-4f;
            double now = Time.realtimeSinceStartupAsDouble;
            // Lane B129 review: the shut rail is laid out with the lines an open would show (read at most once a second),
            // not one blank line each: at UI scale 1.25 the place line wraps, the frame is shorter, and a still kept for
            // the blank layout was the wrong size at the cold open (320x160 kept, 320x124 drawn on the open frame).
            if (read != null && (changed || now >= _nextClosedRead))
            {
                _nextClosedRead = now + 1;
                var info = read();
                // the play time ticks every second: only a new place or an info line of another length is laid out again
                if (changed || info.Place != _closedPlace || info.Info.Length != _closedInfoLength)
                {
                    _closedPlace = info.Place; _closedInfoLength = info.Info.Length;
                    Lines(info);
                    _waiting = false; // only an open reads the name again at each frame
                    _placeChecks = 3;
                    LayoutRevision++;
                }
            }
            if (changed)
            {
                _placedWindowW = w; _placedWindowH = h; _placedScale = scale;
                _placeChecks = 3;
            }
            if (_placeChecks <= 0) return;
            Ui.Show(_frame, true);
            Place();
            _placeChecks--;
        }

        /// <summary>The two lines of an open; <see cref="Waiting"/> while the place's name is still being read.</summary>
        private void Lines(PlaceText info)
        {
            Ui.Text(_place, Unbroken(info.Place)); Ui.Text(_info, Unbroken(info.Info));
            Ui.Show(_place, info.Place.Length != 0);
            Ui.Show(_info, info.Info.Length != 0);
            _waiting = info.Pending;
        }

        /// <summary>The place's name is still being read (the first open in a room may come first).</summary>
        internal bool Waiting => _waiting;

        /// <summary>While <see cref="Waiting"/>: the lines as they are now, read again at each open frame until the name has
        /// come. The map is not touched.</summary>
        internal void Refresh(PlaceText info) => Lines(info);

        /// <summary>Lane B453: the bottom of the block's shown parts on screen (world space: the section list under
        /// them shows only where it clears them); NaN before a layout.</summary>
        internal float ContentBottom
        {
            get
            {
                float bottom = _frame.resolvedStyle.display != DisplayStyle.None ? _frame.worldBound.yMax : _block.worldBound.yMin;
                if (_place.resolvedStyle.display != DisplayStyle.None) bottom = Mathf.Max(bottom, _place.worldBound.yMax);
                if (_info.resolvedStyle.display != DisplayStyle.None) bottom = Mathf.Max(bottom, _info.worldBound.yMax);
                return bottom;
            }
        }

        /// <summary>The block stands aside (off screen) while the Settings categories are in the rail.</summary>
        internal void OnPage(bool options) { _hidden = options; OptionsPanel.Move(_block, !options); }

        /// <summary>The block under the wordmark, across the rail's content, down to its bottom; the map keeps its shape
        /// of the width and shrinks when the lines need the room.</summary>
        internal void Place()
        {
            var rail = _rail.resolvedStyle;
            float word = _wordmark.resolvedStyle.height;
            if (float.IsNaN(rail.height) || rail.height <= 0 || float.IsNaN(word)) return;
            float inner = rail.height - rail.paddingTop - rail.paddingBottom;
            float below = word + _wordmark.resolvedStyle.marginBottom;
            float width = rail.width - rail.paddingLeft - rail.paddingRight;
            // absolute in the rail's padding box (like CSS): its padding is added here, so the block lines up with the wordmark
            var style = _block.style;
            if (style.left.value.value != rail.paddingLeft) style.left = rail.paddingLeft;
            if (style.top.value.value != rail.paddingTop + below) style.top = rail.paddingTop + below;
            if (style.width.value.value != width) style.width = width;
            float height = Mathf.Max(inner - below, 40);
            if (style.height.value.value != height) style.height = height;
            float map = Mathf.Max(width / MapAspect, 24);
            if (_frame.style.height.value.value != map) _frame.style.height = map;
        }

        /// <summary>While the menu is open: the map is drawn once the frame it goes into has its size (one layout after
        /// the open, so <paramref name="laidOut"/> is false in the open's own frame), and again when the frame is no
        /// longer the size the still was made for (a resized window). A room whose map is still loading is asked again,
        /// half a second apart, a dozen times at most.</summary>
        internal void Tick(bool laidOut)
        {
            if (_hidden) return;
            // lane B471: the still may have gone since the last frame (whatever else asks the room map for it frees the
            // one this picture shows): the picture is taken off now, before this frame is drawn
            LivePicture.Check(_picture);
            Place();
            if (!_pending && !laidOut) return;
            var box = _frame.layout;
            if (box.width < 8 || box.height < 8) return;
            float scale = Ui.Instance?.PanelScale ?? 1f;
            int width = Even(box.width * scale), height = Even(box.height * scale);
            int fogRev = RoomMap.MapView.Instance?.FogUiRevision ?? 0;
            // lane B471: the still the picture showed is gone, and the box is as it was drawn for (Back from a sub-page):
            // asked for again, as at an open, until the map comes or the tries run out
            if (!_pending && !_asksDone && Map is { } shown && !LivePicture.Live(shown)) { _pending = true; _retries = 0; _nextTry = 0; }
            if (!_pending)
            {
                if (Mathf.Abs(width - _drawnWidth) <= 2 && Mathf.Abs(height - _drawnHeight) <= 2 && Mathf.Abs(scale - _drawnScale) < 0.01f && fogRev == _drawnFogRevision) return;
                _pending = true; _retries = 0; _nextTry = 0;
            }
            if (!laidOut || Time.realtimeSinceStartupAsDouble < _nextTry) return;
            // lane B140: the box's reading comes before the clock starts, so a hold while it is taken is not the draw's
            // (review: nothing is read, and the hold is 0, without a CPU quota on the run)
            BoxHold.Reading heldFrom = BoxHold.Take();
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            var texture = _draw?.Invoke(width, height);
            DrawMs = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            DrawHoldMs = BoxHold.HoldMs(heldFrom, BoxHold.Take(), DrawMs);
            if (texture == null)
            {
                if (++_retries < Retries) { _nextTry = Time.realtimeSinceStartupAsDouble + RetrySeconds; return; }
                _pending = false;
                _frame.style.display = DisplayStyle.None; // the room's map never came: no empty frame either
                _asksDone = true;
                return;
            }
            _pending = false; _asksDone = false;
            Map = texture;
            _drawnIn = _level; _drawnWidth = width; _drawnHeight = height; _drawnScale = scale;
            _drawnFogRevision = RoomMap.MapView.Instance?.FogUiRevision ?? fogRev;
            LivePicture.Show(_picture, texture); // lane B471: through the one door, never a freed still
        }

        /// <summary>A line as shown: "map 65 `klyt01`" and "Play time 1:02:03" never break inside themselves (a narrow rail
        /// breaks at a separator first); the text itself keeps ordinary spaces.</summary>
        private static string Unbroken(string text)
        {
            if (text.Length == 0) return text;
            string[] parts = text.Split(new[] { PauseInfo.Dot }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].StartsWith("map ", StringComparison.Ordinal) || parts[i].StartsWith("Play time ", StringComparison.Ordinal))
                    parts[i] = parts[i].Replace(' ', Kept);
            return string.Join(PauseInfo.Dot, parts);
        }

        private static int Even(float v) => Mathf.Max(2, Mathf.RoundToInt(v * .5f) * 2);
    }
}
