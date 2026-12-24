using System;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B16 (pickup-toasts): what a chest gives, as a toast feed in the lower middle of the screen instead of the
    /// game's blocking "Obtained X!" window. The core closes the window through the game's own path
    /// (native/ffx-unity-core/src/abi/pickups.rs); this draws what was given. Up to four rows, newest at the bottom;
    /// each stays about 3 s (key items 5 s and gold-edged), then fades; identical pickups within a second merge.
    /// No allocation per frame and nothing drawn while empty.
    /// </summary>
    internal sealed class PickupFeed
    {
        internal const int MaxRows = 4;
        internal const double Stay = 3.0, KeyStay = 5.0, Fade = 0.45, MergeWindow = 1.0, SlideIn = 0.18;
        /// <summary>The most a row's words are wide: one line always, a longer text ends in an ellipsis on screen
        /// (lane B370: what a mod's toast may say is checked against this).</summary>
        internal const float TextMaxWidth = 380;
        /// <summary>A row's height and the gap above it (reference pixels at 1280×720).</summary>
        private const float RowHeight = 34, Gap = 4;
        private static readonly Color Panel = new Color32(10, 26, 38, 224), KeyEdge = new Color32(243, 199, 135, 255),
            ItemEdge = new Color32(132, 200, 186, 255);

        /// <summary>One shown pickup: what the row says and when it goes.</summary>
        internal struct Entry
        {
            public byte Kind;
            public uint Id, Count;
            public string Name;
            public double Shown, Merged, Until;
            public bool Live;
        }

        private readonly VisualElement _root;
        private readonly Row[] _rows = new Row[MaxRows];
        private readonly Entry[] _entries = new Entry[MaxRows];
        private readonly List<PickupClaim> _claims = new();
        private int _count;
        private bool _shown, _covered;

        /// <summary>The rows shown now, oldest first (for checks).</summary>
        internal int Count => _count;
        /// <summary>Raised for every claimed field pickup (toast or classic), with its formatted text.</summary>
        internal event Action<PickupClaim, string> Received;
        internal Entry this[int i] => _entries[i];
        internal string RowText(int i) => _rows[i].Text.text;
        /// <summary>How wide row <paramref name="i"/>'s words are as the row's font and size draw them (for checks):
        /// over <see cref="TextMaxWidth"/> the row ends in an ellipsis. The row must be in a laid-out panel.</summary>
        internal float RowTextWidth(int i) => _rows[i].TextWidth();

        internal PickupFeed(VisualElement root)
        {
            _root = new VisualElement { name = "pickup-feed", pickingMode = PickingMode.Ignore };
            _root.style.position = Position.Absolute;
            // Lower middle: centred horizontally (x = 0.5) with the newest row's middle at y = 0.8 of the screen
            // height (bottom at 20% from the bottom, shifted down by half a row). Older rows stack above it.
            _root.style.left = Length.Percent(50);
            _root.style.bottom = Length.Percent(20);
            _root.style.translate = new Translate(Length.Percent(-50), RowHeight * 0.5f);
            _root.style.flexDirection = FlexDirection.Column;
            _root.style.alignItems = Align.Center;
            Ui.Safe(root).Add(_root); // lane B11
            for (int i = 0; i < MaxRows; i++) _rows[i] = new Row(_root);
            Ui.Show(_root, false);
        }

        /// <summary>
        /// Takes the core's claims (which also closes the game's window), then lays the rows out. While
        /// <paramref name="covered"/> (a menu or the pause screen is up) the feed is hidden; its rows keep their time.
        /// </summary>
        internal void Tick(FfxGame game, Func<PickupClaim, string> nameOf, double now, bool covered = false)
        {
            Cover(covered, now);
            _claims.Clear();
            game.Pickups(_claims);
            for (int i = 0; i < _claims.Count; i++)
            {
                var c = _claims[i];
                Debug.Log(c.Toast
                    ? $"ffx pickup: toast update {c.Update} window {c.Window} treasure {c.Treasure} kind {c.Kind} id 0x{c.Id:x} count {c.Count}"
                    : $"ffx pickup: classic update {c.Update} window {c.Window} treasure {c.Treasure} kind {c.Kind} id 0x{c.Id:x} count {c.Count}");
                string itemName = c.Toast || Received != null ? nameOf(c) : "";
                if (c.Toast) Add(c.Kind, c.Id, c.Count, itemName, now);
                Received?.Invoke(c, Text(c.Kind, itemName, c.Count));
            }
            Render(now);
        }

        /// <summary>
        /// Hides the feed while a menu or the pause screen covers the field, and stops its clock: a pickup just before
        /// the menu opened is still there, for the time it had left, when the menu closes.
        /// </summary>
        internal void Cover(bool covered, double now)
        {
            if (covered == _covered) return;
            _covered = covered;
            if (covered) { _coveredAt = now; return; }
            double away = now - _coveredAt;
            for (int i = 0; i < _count; i++)
            {
                _entries[i].Shown += away;
                _entries[i].Merged += away;
                _entries[i].Until += away;
            }
        }

        private double _coveredAt;

        /// <summary>Adds one pickup (merging with an identical one of the last second), dropping the oldest at five.</summary>
        internal void Add(byte kind, uint id, uint count, string name, double now)
        {
            // Under cover the clock is stopped at the moment the cover came: a pickup then gets its full time after it.
            if (_covered) now = _coveredAt;
            for (int i = _count - 1; i >= 0; i--)
            {
                ref var e = ref _entries[i];
                // lane B396: the same words too; mod toasts all come as id 0 of their kind, and two different
                // messages close together (a mod stopped, another mod's refusal) are two rows, not the first one's
                if (e.Kind != kind || e.Id != id || now - e.Merged > MergeWindow || kind == 5
                    || !string.Equals(e.Name, name, StringComparison.Ordinal)) continue;
                e.Count += count;
                e.Merged = now;
                e.Until = now + Duration(kind);
                _rows[i].Set(e);
                return;
            }
            if (_count == MaxRows)
            {
                for (int i = 1; i < MaxRows; i++) { _entries[i - 1] = _entries[i]; _rows[i - 1].Set(_entries[i - 1]); }
                _count--;
            }
            _entries[_count] = new Entry { Kind = kind, Id = id, Count = count, Name = name, Shown = now, Merged = now, Until = now + Duration(kind), Live = true };
            _rows[_count].Set(_entries[_count]);
            _count++;
        }

        private static double Duration(byte kind) => kind == 10 ? KeyStay : Stay;

        /// <summary>The box the feed is placed in (the UI's safe area).</summary>
        internal VisualElement Layer => _root.parent;
        /// <summary>How far the feed stands from its own place (lane B610).</summary>
        internal Vector2 Moved { get; private set; }

        /// <summary>
        /// Lane B610: moves the feed, all its rows at once, the shortest way to where it covers none of
        /// <paramref name="windows"/> (the mods' windows, in <see cref="Layer"/>'s own pixels); back to its own place when
        /// nothing is in the way there. Nothing is written while the place stays the same.
        /// </summary>
        internal void KeepClear(List<HudKeepOut> windows)
        {
            var at = _root.layout;
            var layer = Layer != null ? Layer.layout.size : Vector2.zero;
            if (float.IsNaN(at.width) || at.width <= 1f || at.height <= 1f || layer.x <= 1f || layer.y <= 1f) return;
            var own = new Rect(at.x - at.width * 0.5f, at.y + RowHeight * 0.5f, at.width, at.height);
            var move = ClearOf(own, windows, layer);
            if ((move - Moved).sqrMagnitude < 0.01f) return;
            Moved = move;
            _root.style.translate = new Translate(
                move.x == 0f ? Length.Percent(-50) : new Length(move.x - at.width * 0.5f), RowHeight * 0.5f + move.y);
        }

        /// <summary>Back to its own place (lane B610): no row shows, or no mods run whose windows it stood clear of.</summary>
        internal void BackToPlace()
        {
            if (Moved == Vector2.zero) return;
            Moved = Vector2.zero;
            _root.style.translate = new Translate(Length.Percent(-50), RowHeight * 0.5f);
        }

        /// <summary>The shortest move that takes <paramref name="own"/> clear of every window and keeps it on the screen: beside
        /// one window's edge along x, one's along y, or both. None when there is no such place (the windows fill the
        /// screen): then the feed stays where the player looks for it.</summary>
        internal static Vector2 ClearOf(Rect own, List<HudKeepOut> windows, Vector2 layer)
        {
            const float gap = 8f;
            bool Free(Vector2 by)
            {
                var r = new Rect(own.position + by, own.size);
                if (by != Vector2.zero && (r.xMin < gap || r.yMin < gap || r.xMax > layer.x - gap || r.yMax > layer.y - gap)) return false;
                for (int i = 0; i < windows.Count; i++)
                    if (windows[i].IsValid && windows[i].Bounds.Overlaps(r)) return false;
                return true;
            }
            if (Free(Vector2.zero)) return Vector2.zero;
            var best = Vector2.zero;
            float least = float.PositiveInfinity;
            // 0 is no move along that axis; 2i+1 and 2i+2 are the two sides of window i
            int sides = 2 * windows.Count + 1;
            for (int a = 0; a < sides; a++)
            {
                var wa = a == 0 ? default : windows[(a - 1) / 2].Bounds;
                float dy = a == 0 ? 0f : (a & 1) == 1 ? wa.yMin - gap - own.yMax : wa.yMax + gap - own.yMin;
                for (int b = 0; b < sides; b++)
                {
                    var wb = b == 0 ? default : windows[(b - 1) / 2].Bounds;
                    float dx = b == 0 ? 0f : (b & 1) == 1 ? wb.xMin - gap - own.xMax : wb.xMax + gap - own.xMin;
                    float way = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (way >= least || !Free(new Vector2(dx, dy))) continue;
                    least = way;
                    best = new Vector2(dx, dy);
                }
            }
            return best;
        }

        /// <summary>Fades and drops rows that are due; hides the whole feed when none is left.</summary>
        internal void Render(double now)
        {
            int kept = 0;
            for (int i = 0; i < _count; i++)
            {
                if (now >= _entries[i].Until && !_covered) continue;
                if (kept != i) { _entries[kept] = _entries[i]; _rows[kept].Set(_entries[kept]); }
                kept++;
            }
            for (int i = kept; i < _count; i++) _entries[i].Live = false;
            _count = kept;
            for (int i = 0; i < MaxRows; i++)
            {
                bool live = i < _count;
                _rows[i].Show(live);
                if (!live) continue;
                double left = _entries[i].Until - now, age = now - _entries[i].Shown;
                // A short rise from below, then the fade at the end. The row's slot opens with the rise and
                // closes with the fade, so the rows around it move smoothly instead of jumping a row's height.
                float alpha = Mathf.Clamp01((float)Math.Min(age / SlideIn, left / Fade));
                _rows[i].Fade(alpha, (float)Math.Max(0, 1 - age / SlideIn) * 12, alpha * alpha * (3 - 2 * alpha));
            }
            bool shown = _count != 0 && !_covered;
            if (shown != _shown) { _shown = shown; Ui.Show(_root, shown); }
        }

        /// <summary>The row's words: "Potion ×2", "1,000 gil", or the name alone for one piece of equipment or a key item.</summary>
        internal static string Text(byte kind, string name, uint count)
        {
            if (kind == 0) return count.ToString("N0", CultureInfo.InvariantCulture) + " gil";
            if (kind == 2 && count != 1) return name + " ×" + count.ToString(CultureInfo.InvariantCulture);
            return name;
        }

        private sealed class Row
        {
            internal readonly VisualElement Root, Icon;
            internal readonly Label Text, Glyph;
            private byte _kind = 255;
            private float _alpha = -1, _shift = 1, _open = -1;

            internal Row(VisualElement parent)
            {
                Root = new VisualElement { pickingMode = PickingMode.Ignore };
                Root.style.flexDirection = FlexDirection.Row;
                Root.style.alignItems = Align.Center;
                // A fixed height (the 24 px icon and 5 px above and below) that Fade opens and closes.
                Root.style.height = RowHeight;
                Root.style.marginTop = Gap;
                Root.style.flexShrink = 0;
                Root.style.overflow = Overflow.Hidden;
                Root.style.paddingLeft = 8; Root.style.paddingRight = 14;
                Root.style.backgroundColor = Panel;
                // square on the left, so the accent bar runs the row's full height
                Root.style.borderTopLeftRadius = Root.style.borderBottomLeftRadius = 0;
                Root.style.borderTopRightRadius = Root.style.borderBottomRightRadius = 6;
                Root.style.borderLeftWidth = 3;
                Icon = new VisualElement { pickingMode = PickingMode.Ignore };
                Icon.style.width = Icon.style.height = 24;
                Icon.style.marginRight = 9;
                Icon.style.borderTopLeftRadius = Icon.style.borderTopRightRadius =
                    Icon.style.borderBottomLeftRadius = Icon.style.borderBottomRightRadius = 12;
                Icon.style.justifyContent = Justify.Center;
                Icon.style.alignItems = Align.Center;
                Glyph = new Label { pickingMode = PickingMode.Ignore };
                Glyph.style.fontSize = 14; Glyph.style.color = (Color)new Color32(14, 30, 40, 255);
                Glyph.style.unityFontStyleAndWeight = FontStyle.Bold;
                Glyph.style.paddingLeft = Glyph.style.paddingRight = Glyph.style.paddingTop = Glyph.style.paddingBottom = 0;
                Glyph.style.marginLeft = Glyph.style.marginRight = Glyph.style.marginBottom = 0;
                Glyph.style.marginTop = -1; // the letters' line box sits them about a pixel low in the circle
                Icon.Add(Glyph);
                Text = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
                Text.style.fontSize = 19;
                Text.style.color = (Color)new Color32(244, 245, 236, 255);
                Text.style.paddingLeft = Text.style.paddingRight = Text.style.paddingTop = Text.style.paddingBottom = 0;
                Text.style.marginLeft = Text.style.marginRight = Text.style.marginTop = Text.style.marginBottom = 0;
                // one line always: a very long name ends in an ellipsis instead of growing the row
                Text.style.whiteSpace = WhiteSpace.NoWrap;
                Text.style.maxWidth = TextMaxWidth;
                Text.style.overflow = Overflow.Hidden;
                Text.style.textOverflow = TextOverflow.Ellipsis;
                Root.Add(Icon); Root.Add(Text);
                parent.Add(Root);
                Ui.Show(Root, false);
            }

            internal float TextWidth() =>
                Text.MeasureTextSize(Text.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;

            internal void Set(in Entry e)
            {
                Ui.Text(Text, PickupFeed.Text(e.Kind, e.Name, e.Count));
                if (_kind == e.Kind) return;
                _kind = e.Kind;
                // A small round icon by kind: G gil, a potion-green dot for items, a steel E for equipment, a gold K.
                (Color fill, string glyph) = e.Kind switch
                {
                    0 => ((Color)new Color32(240, 200, 96, 255), "G"),
                    5 => ((Color)new Color32(160, 184, 214, 255), "E"),
                    10 => ((Color)new Color32(243, 199, 135, 255), "K"),
                    _ => ((Color)new Color32(132, 200, 186, 255), "I"),
                };
                Icon.style.backgroundColor = fill;
                Glyph.text = glyph;
                bool key = e.Kind == 10;
                Root.style.borderLeftColor = key ? KeyEdge : ItemEdge;
                Text.style.color = key ? (Color)new Color32(255, 225, 170, 255) : (Color)new Color32(244, 245, 236, 255);
                Text.style.unityFontStyleAndWeight = key ? FontStyle.Bold : FontStyle.Normal;
            }

            internal void Show(bool on) => Ui.Show(Root, on);

            /// <summary>
            /// Opacity, the vertical rise offset and how open the row's slot is (0..1 of its height and gap). Small
            /// steps are skipped, but the end values (opacity 1, offset 0, fully open or shut) are always written
            /// exactly.
            /// </summary>
            internal void Fade(float alpha, float shift, float open)
            {
                alpha = Mathf.Clamp01(alpha);
                open = Mathf.Clamp01(open);
                if (alpha != _alpha && (Math.Abs(alpha - _alpha) > 0.004f || alpha == 0 || alpha == 1))
                {
                    _alpha = alpha;
                    Root.style.opacity = alpha;
                }
                if (shift != _shift && (Math.Abs(shift - _shift) > 0.05f || shift == 0))
                {
                    _shift = shift;
                    Root.style.translate = new Translate(0, shift);
                }
                if (open != _open && (Math.Abs(open - _open) > 0.002f || open == 0 || open == 1))
                {
                    _open = open;
                    Root.style.height = RowHeight * open;
                    Root.style.marginTop = Gap * open;
                }
            }
        }
    }
}
