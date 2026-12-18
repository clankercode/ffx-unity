// FFXU (lane B463b, airship-map-design): the looks' place labels and title, on the stage's own panel. Three kinds, one
// per look: a paper tag flown from the pin (paper), lettering inked on the chart with its ground cleared (vellum), an
// instrument readout with corner brackets (chart). Every state change is eased (hover in 150 ms, out 120 ms, active
// 180 ms, select 550 ms; never linear), and labels are scaled, never re-laid out, so text never reflows mid-ease.
// Sizes are panel units, which are 1080p pixels (the stage's panel matches the screen's height to 1080).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace FFXU.Runtime.AirshipMapLooks
{
    /// <summary>A label's eased values at one moment (what the stage reads to pose its pins too).</summary>
    internal struct LookLabelLook
    {
        public float Scale, Alpha, PlateAlpha, Deco, Sel;
        public Color Text, Plate;
    }

    internal sealed class LookLabels : IDisposable
    {
        private sealed class Item
        {
            public VisualElement Box = null!;
            public Label Text = null!;
            public VisualElement Plate = null!;
            public VisualElement? Halo, Shadow, Marker, Ring, Rule;
            public VisualElement[]? Corners;
            public bool Left;
            public LookTween Scale, Alpha, PlateAlpha, Deco, Sel, TR, TG, TB, PR, PG, PB;
        }

        private const float Dot = 7f, Diamond = 8f, Gap = 9f;

        private readonly VisualElement _layer;
        private readonly LookDesign _design;
        private readonly LookPlace[] _places;
        private readonly Item[] _items;

        public LookLabels(VisualElement root, LookDesign design, LookPlace[] places)
        {
            _design = design;
            _places = places;
            _layer = new VisualElement { name = "airship-look-labels", pickingMode = PickingMode.Ignore };
            Fill(_layer);
            root.Add(_layer);
            _items = new Item[places.Length];
            for (int i = 0; i < places.Length; i++)
            {
                // a place in the board's east quarter flies its label west, so no label runs off the board
                _items[i] = Build(places[i], places[i].Uv.x > 0.74f);
                Apply(_items[i], 0, 0f, true);
            }
            BuildTitle();
        }

        public void Dispose() => _layer.RemoveFromHierarchy();

        // ---- fonts ----

        private static readonly Dictionary<string, FontAsset?> Fonts = new Dictionary<string, FontAsset?>(StringComparer.Ordinal);

        /// <summary>A look's typeface (a TTF in a Resources folder) as a dynamic SDF asset, made once.</summary>
        internal static FontAsset? FontFor(string resource)
        {
            if (Fonts.TryGetValue(resource, out var have)) return have;
            var ttf = Resources.Load<Font>(resource);
            FontAsset? asset = null;
            if (ttf != null)
            {
                asset = FontAsset.CreateFontAsset(ttf, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024) ?? FontAsset.CreateFontAsset(ttf);
                // Unity 6.3 TextCore can zero letter spacing on dynamically added kerning pairs: none are read
                if (asset != null) asset.getFontFeatures = false;
            }
            else Debug.LogWarning("ffx airship look: font " + resource + " is missing");
            Fonts[resource] = asset;
            return asset;
        }

        private static void SetFont(VisualElement e, string resource, float size, float spacingPx)
        {
            var asset = FontFor(resource);
            if (asset != null) e.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromSDFFont(asset));
            e.style.fontSize = size;
            // TextCore's letter spacing is in hundredths of the font size
            e.style.letterSpacing = size > 0f ? spacingPx * 100f / size : 0f;
        }

        // ---- a soft-edged sheet: the cleared ground under inked names, the paper tag's shadow ----

        private static Texture2D? _soft;
        private const int SoftSize = 64, SoftSlice = 24;

        private static Texture2D Soft()
        {
            if (_soft != null) return _soft;
            var t = new Texture2D(SoftSize, SoftSize, TextureFormat.RGBA32, false, true)
            {
                name = "FFXU airship look soft sheet", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color32[SoftSize * SoftSize];
            const float inner = 26f, reach = 22f;
            for (int y = 0; y < SoftSize; y++)
            for (int x = 0; x < SoftSize; x++)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(x + 0.5f - SoftSize * 0.5f) - (SoftSize * 0.5f - inner));
                float dy = Mathf.Max(0f, Mathf.Abs(y + 0.5f - SoftSize * 0.5f) - (SoftSize * 0.5f - inner));
                float d = Mathf.Sqrt(dx * dx + dy * dy) / reach;
                float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(d));
                px[y * SoftSize + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * a * 255f));
            }
            t.SetPixels32(px);
            t.Apply(false, true);
            _soft = t;
            return t;
        }

        private static VisualElement SoftSheet(float left, float top, float right, float bottom)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.style.position = Position.Absolute;
            e.style.left = left; e.style.top = top; e.style.right = right; e.style.bottom = bottom;
            e.style.backgroundImage = new StyleBackground(Soft());
            e.style.unitySliceLeft = SoftSlice; e.style.unitySliceRight = SoftSlice;
            e.style.unitySliceTop = SoftSlice; e.style.unitySliceBottom = SoftSlice;
            return e;
        }

        private static void Fill(VisualElement e)
        {
            e.style.position = Position.Absolute;
            e.style.left = 0; e.style.top = 0; e.style.right = 0; e.style.bottom = 0;
        }

        private static void Border(VisualElement e, float width, Color c)
        {
            e.style.borderLeftWidth = width; e.style.borderRightWidth = width;
            e.style.borderTopWidth = width; e.style.borderBottomWidth = width;
            e.style.borderLeftColor = c; e.style.borderRightColor = c; e.style.borderTopColor = c; e.style.borderBottomColor = c;
        }

        private static void Round(VisualElement e, float r)
        {
            e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r;
            e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r;
        }

        private Label Text(string name)
        {
            var d = _design;
            var l = new Label(d.Upper ? name.ToUpperInvariant() : name) { pickingMode = PickingMode.Ignore };
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.unityTextAlign = TextAnchor.MiddleLeft;
            SetFont(l, d.Font, d.TypeSize, d.LetterSpacing);
            return l;
        }

        // ---- building ----

        private Item Build(LookPlace place, bool left)
        {
            var d = _design;
            var it = new Item { Left = left };
            var box = new VisualElement { name = "airship-look-label-" + place.Id, pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.flexDirection = left ? FlexDirection.RowReverse : FlexDirection.Row;
            box.style.alignItems = Align.Center;
            it.Box = box;
            var textBox = new VisualElement { pickingMode = PickingMode.Ignore };
            textBox.style.flexDirection = FlexDirection.Row;
            textBox.style.alignItems = Align.Center;
            it.Text = Text(place.Name);

            switch (d.Labels)
            {
                case LookLabelKind.Flag:
                {
                    // a paper tag flown from the pin: crisp cut edges, a soft shadow on the board, a darker fold where
                    // it wraps the needle
                    it.Shadow = SoftSheet(1f, 2f, -4f, -5f);
                    it.Shadow.style.unityBackgroundImageTintColor = LookColour.Alpha(d.Ink, 0.30f);
                    box.Add(it.Shadow);
                    it.Plate = textBox;
                    textBox.style.paddingLeft = left ? 9f : 10f; textBox.style.paddingRight = left ? 10f : 9f;
                    textBox.style.paddingTop = 3f; textBox.style.paddingBottom = 4f;
                    Round(textBox, 1.5f);
                    Border(textBox, 1f, LookColour.Alpha(d.Ink, 0.22f));
                    var fold = LookColour.Alpha(d.Ink, 0.38f);
                    if (left) { textBox.style.borderRightWidth = 2.5f; textBox.style.borderRightColor = fold; }
                    else { textBox.style.borderLeftWidth = 2.5f; textBox.style.borderLeftColor = fold; }
                    textBox.Add(it.Text);
                    box.Add(textBox);
                    box.style.transformOrigin = new TransformOrigin(Length.Percent(left ? 100f : 0f), Length.Percent(50f));
                    box.style.translate = new Translate(Length.Percent(left ? -100f : 0f), Length.Percent(-50f));
                    break;
                }
                case LookLabelKind.Ink:
                {
                    // an ink dot on the place, the name lettered beside it on cleared paper, a rule drawn under it on
                    // hover, a red ring and red ink when chosen
                    var marker = new VisualElement { pickingMode = PickingMode.Ignore };
                    marker.style.width = Dot; marker.style.height = Dot;
                    Round(marker, Dot * 0.5f);
                    marker.style.backgroundColor = d.Ink;
                    var ring = new VisualElement { pickingMode = PickingMode.Ignore };
                    ring.style.position = Position.Absolute;
                    ring.style.left = -6f; ring.style.top = -6f; ring.style.width = Dot + 12f; ring.style.height = Dot + 12f;
                    Round(ring, (Dot + 12f) * 0.5f);
                    Border(ring, 1.5f, d.Accent);
                    marker.Add(ring);
                    it.Marker = marker; it.Ring = ring;
                    box.Add(marker);
                    var gap = new VisualElement { pickingMode = PickingMode.Ignore };
                    gap.style.width = Gap;
                    box.Add(gap);
                    it.Halo = SoftSheet(-16f, -10f, -16f, -9f);
                    it.Halo.style.unityBackgroundImageTintColor = LookColour.Alpha(d.Halo, d.HaloAlpha);
                    textBox.Add(it.Halo);
                    it.Plate = textBox;
                    textBox.Add(it.Text);
                    var rule = new VisualElement { pickingMode = PickingMode.Ignore };
                    rule.style.position = Position.Absolute;
                    rule.style.left = 0f; rule.style.right = 0f; rule.style.bottom = -1f; rule.style.height = 1.25f;
                    rule.style.transformOrigin = new TransformOrigin(Length.Percent(left ? 100f : 0f), Length.Percent(50f));
                    textBox.Add(rule);
                    it.Rule = rule;
                    box.Add(textBox);
                    box.style.transformOrigin = new TransformOrigin(Length.Percent(left ? 100f : 0f), Length.Percent(50f));
                    box.style.translate = new Translate(Length.Percent(left ? -100f : 0f), Length.Percent(-50f));
                    break;
                }
                default:
                {
                    // a brass diamond on the place; the readout beside it gains corner brackets and a plate on hover
                    var marker = new VisualElement { pickingMode = PickingMode.Ignore };
                    marker.style.width = Diamond; marker.style.height = Diamond;
                    marker.style.rotate = new Rotate(new Angle(45f, AngleUnit.Degree));
                    Border(marker, 1.5f, d.Accent);
                    it.Marker = marker;
                    box.Add(marker);
                    var gap = new VisualElement { pickingMode = PickingMode.Ignore };
                    gap.style.width = Gap + 3f;
                    box.Add(gap);
                    it.Halo = SoftSheet(-18f, -11f, -18f, -11f);
                    it.Halo.style.unityBackgroundImageTintColor = LookColour.Alpha(d.Halo, d.HaloAlpha);
                    textBox.Add(it.Halo);
                    var plate = new VisualElement { pickingMode = PickingMode.Ignore };
                    plate.style.position = Position.Absolute;
                    plate.style.left = -8f; plate.style.right = -8f; plate.style.top = -4f; plate.style.bottom = -4f;
                    textBox.Add(plate);
                    it.Plate = plate;
                    textBox.Add(it.Text);
                    it.Corners = new VisualElement[4];
                    for (int c = 0; c < 4; c++)
                    {
                        var k = new VisualElement { pickingMode = PickingMode.Ignore };
                        k.style.position = Position.Absolute;
                        k.style.width = 6f; k.style.height = 6f;
                        bool l = c == 0 || c == 3, t = c < 2;
                        if (l) { k.style.borderLeftWidth = 1.5f; k.style.borderLeftColor = d.Accent; }
                        else { k.style.borderRightWidth = 1.5f; k.style.borderRightColor = d.Accent; }
                        if (t) { k.style.borderTopWidth = 1.5f; k.style.borderTopColor = d.Accent; }
                        else { k.style.borderBottomWidth = 1.5f; k.style.borderBottomColor = d.Accent; }
                        textBox.Add(k);
                        it.Corners[c] = k;
                    }
                    box.Add(textBox);
                    box.style.transformOrigin = new TransformOrigin(Length.Percent(left ? 100f : 0f), Length.Percent(50f));
                    box.style.translate = new Translate(Length.Percent(left ? -100f : 0f), Length.Percent(-50f));
                    break;
                }
            }
            _layer.Add(box);
            return it;
        }

        /// <summary>The look's title, top left on the 8-unit grid: the place name of the map and one quiet line.</summary>
        private void BuildTitle()
        {
            var d = _design;
            var block = new VisualElement { name = "airship-look-title", pickingMode = PickingMode.Ignore };
            block.style.position = Position.Absolute;
            block.style.left = 64f; block.style.top = 48f;
            string title, line;
            switch (d.Labels)
            {
                case LookLabelKind.Flag: title = "Spira"; line = "Where shall we fly?"; break;
                case LookLabelKind.Ink: title = "Spira"; line = "as charted from the Fahrenheit"; break;
                default: title = "FAHRENHEIT  NAVIGATION"; line = "SELECT DESTINATION"; break;
            }
            var t = new Label(title) { pickingMode = PickingMode.Ignore };
            t.style.marginLeft = 0; t.style.marginTop = 0; t.style.paddingLeft = 0; t.style.paddingTop = 0;
            SetFont(t, d.TitleFont, d.TitleSize, d.Labels == LookLabelKind.Bracket ? 3.2f : d.Labels == LookLabelKind.Flag ? 1.2f : 0.6f);
            t.style.color = d.TitleColour;
            block.Add(t);
            var rule = new VisualElement { pickingMode = PickingMode.Ignore };
            rule.style.height = d.Labels == LookLabelKind.Bracket ? 1f : 1.5f;
            rule.style.width = d.Labels == LookLabelKind.Bracket ? 240f : 136f;
            rule.style.marginTop = 6f; rule.style.marginBottom = 8f;
            rule.style.backgroundColor = LookColour.Alpha(d.Labels == LookLabelKind.Bracket ? d.Line : d.TitleColour, d.Labels == LookLabelKind.Bracket ? 0.55f : 0.7f);
            block.Add(rule);
            var l = new Label(line) { pickingMode = PickingMode.Ignore };
            l.style.marginLeft = 0; l.style.marginTop = 0; l.style.paddingLeft = 0; l.style.paddingTop = 0;
            SetFont(l, d.Font, d.TypeSize, d.LetterSpacing);
            // the title block sits on the table, not the map: its own colour (the ink on the paper look's linen, parchment
            // on the vellum look's dark desk)
            l.style.color = d.Labels == LookLabelKind.Bracket ? d.Line : LookColour.Alpha(d.TitleColour, 0.78f);
            block.Add(l);
            _layer.Add(block);
        }

        // ---- states ----

        public void SetState(int index, int state, float now, bool snap)
        {
            if ((uint)index >= (uint)_items.Length) return;
            Apply(_items[index], state, now, snap);
        }

        private void Apply(Item it, int state, float now, bool snap)
        {
            var s = _design.For(state);
            // toward hover quick, back to idle quicker, to active a touch slower, to selected deliberate
            float t; LookCurve curve;
            switch (state)
            {
                case 3: t = LookDesign.SelectIn; curve = LookCurve.InOutCubic; break;
                case 2: t = LookDesign.ActiveIn; curve = LookCurve.OutCubic; break;
                case 1: t = LookDesign.HoverIn; curve = LookCurve.OutCubic; break;
                default: t = LookDesign.HoverOut; curve = LookCurve.OutCubic; break;
            }
            if (snap) t = 0f;
            _dirty = true;
            float deco = state == 0 ? 0f : 1f, sel = state == 3 ? 1f : 0f;
            To(ref it.Scale, s.Scale, now, t, curve);
            To(ref it.Alpha, s.Alpha, now, t, curve);
            To(ref it.PlateAlpha, s.PlateAlpha, now, t, curve);
            To(ref it.Deco, deco, now, t, curve);
            // the chosen mark settles with a little weight
            To(ref it.Sel, sel, now, sel > 0f ? t : t * 0.8f, sel > 0f ? LookCurve.OutBack : LookCurve.OutCubic);
            To(ref it.TR, s.Text.r, now, t, curve); To(ref it.TG, s.Text.g, now, t, curve); To(ref it.TB, s.Text.b, now, t, curve);
            To(ref it.PR, s.Plate.r, now, t, curve); To(ref it.PG, s.Plate.g, now, t, curve); To(ref it.PB, s.Plate.b, now, t, curve);
        }

        private static void To(ref LookTween tw, float value, float now, float duration, LookCurve curve)
        {
            if (duration <= 0f) tw.Snap(value);
            else tw.To(value, now, duration, curve);
        }

        public LookLabelLook Current(int index, float now)
        {
            var it = _items[index];
            return new LookLabelLook
            {
                Scale = it.Scale.Value(now), Alpha = it.Alpha.Value(now), PlateAlpha = it.PlateAlpha.Value(now),
                Deco = it.Deco.Value(now), Sel = it.Sel.Value(now),
                Text = new Color(it.TR.Value(now), it.TG.Value(now), it.TB.Value(now), 1f),
                Plate = new Color(it.PR.Value(now), it.PG.Value(now), it.PB.Value(now), 1f),
            };
        }

        // ---- each frame ----

        // A label is posed again only while it eases, when the view moved, or once after it settles (its final values):
        // every style write dirties the panel, and the stage-1 cost run wrote them all every frame for a still view.
        private bool _dirty = true;

        /// <summary>Every label's every value has reached its target.</summary>
        public bool Settled(float now)
        {
            for (int i = 0; i < _items.Length; i++)
            {
                var it = _items[i];
                if (!it.Scale.Settled(now) || !it.Alpha.Settled(now) || !it.PlateAlpha.Settled(now) || !it.Deco.Settled(now)
                    || !it.Sel.Settled(now) || !it.TR.Settled(now) || !it.TG.Settled(now) || !it.TB.Settled(now)
                    || !it.PR.Settled(now) || !it.PG.Settled(now) || !it.PB.Settled(now))
                    return false;
            }
            return true;
        }

        /// <summary>Puts every label on its place as <paramref name="cam"/> sees it now and draws its eased state; does
        /// nothing when nothing changed (<paramref name="viewMoved"/> false, every label settled and already posed).</summary>
        public void Tick(float now, Camera cam, bool viewMoved = true)
        {
            bool settled = Settled(now);
            if (!viewMoved && !_dirty && settled) return;
            // still easing: pose again next frame; just settled: this pose is the final one
            _dirty = !settled;
            float h = Mathf.Max(1, Screen.height);
            float toPanel = 1080f / h; // the panel matches the screen's height to 1080 units
            for (int i = 0; i < _items.Length; i++)
            {
                var it = _items[i];
                var sp = cam.WorldToScreenPoint(_places[i].Anchor);
                if (sp.z <= 0f)
                {
                    it.Box.style.display = DisplayStyle.None;
                    continue;
                }
                it.Box.style.display = DisplayStyle.Flex;
                float x = sp.x * toPanel, y = (h - sp.y) * toPanel;
                var look = Current(i, now);
                Pose(it, look, x, y);
            }
        }

        private void Pose(Item it, LookLabelLook v, float x, float y)
        {
            var d = _design;
            var st = it.Box.style;
            switch (d.Labels)
            {
                case LookLabelKind.Flag:
                    // the tag's edge rides the needle just under the pin's head
                    st.left = x; st.top = y;
                    break;
                case LookLabelKind.Ink:
                    st.left = it.Left ? x + Dot * 0.5f : x - Dot * 0.5f; st.top = y;
                    st.transformOrigin = new TransformOrigin(it.Left ? Length.Percent(100f) : Dot * 0.5f, Length.Percent(50f));
                    break;
                default:
                {
                    float half = Diamond * 0.5f + 1f;
                    st.left = it.Left ? x + half : x - half; st.top = y;
                    st.transformOrigin = new TransformOrigin(it.Left ? Length.Percent(100f) : half, Length.Percent(50f));
                    break;
                }
            }
            st.scale = new Scale(new Vector3(v.Scale, v.Scale, 1f));
            st.opacity = v.Alpha;
            it.Text.style.color = v.Text;
            switch (d.Labels)
            {
                case LookLabelKind.Flag:
                    it.Plate.style.backgroundColor = LookColour.Alpha(v.Plate, v.PlateAlpha);
                    // the tag lifts off the board as it is hovered: its shadow grows and softens
                    if (it.Shadow != null)
                    {
                        float lift = v.Deco * 2f + v.Sel * 1.5f;
                        it.Shadow.style.left = 1f + lift * 0.6f; it.Shadow.style.top = 2f + lift;
                        it.Shadow.style.right = -4f - lift * 0.8f; it.Shadow.style.bottom = -5f - lift * 1.2f;
                        it.Shadow.style.unityBackgroundImageTintColor = LookColour.Alpha(d.Ink, 0.26f + 0.08f * v.Deco);
                    }
                    break;
                case LookLabelKind.Ink:
                    if (it.Marker != null)
                    {
                        it.Marker.style.backgroundColor = v.Text;
                        float m = 1f + 0.2f * v.Deco;
                        it.Marker.style.scale = new Scale(new Vector3(m, m, 1f));
                    }
                    if (it.Ring != null)
                    {
                        float r = Mathf.Max(0f, 0.55f + 0.45f * v.Sel);
                        it.Ring.style.scale = new Scale(new Vector3(r, r, 1f));
                        it.Ring.style.opacity = Mathf.Clamp01(v.Sel);
                    }
                    if (it.Rule != null)
                    {
                        it.Rule.style.backgroundColor = LookColour.Alpha(v.Text, 0.85f);
                        it.Rule.style.scale = new Scale(new Vector3(Mathf.Clamp01(v.Deco), 1f, 1f));
                    }
                    if (it.Halo != null) it.Halo.style.opacity = 0.82f + 0.18f * v.Deco;
                    break;
                default:
                {
                    it.Plate.style.backgroundColor = LookColour.Alpha(v.Plate, v.PlateAlpha);
                    if (it.Marker != null)
                    {
                        it.Marker.style.backgroundColor = LookColour.Alpha(d.Accent, Mathf.Clamp01(v.Sel));
                        float m = 1f + 0.25f * Mathf.Clamp01(v.Deco) + 0.15f * v.Sel;
                        it.Marker.style.scale = new Scale(new Vector3(m, m, 1f));
                    }
                    if (it.Corners != null)
                    {
                        // the brackets close in on the readout as it is hovered
                        float off = 8f + 6f * (1f - Mathf.Clamp01(v.Deco));
                        float a = Mathf.Clamp01(v.Deco) * (1f - 0.6f * Mathf.Clamp01(v.Sel));
                        for (int c = 0; c < 4; c++)
                        {
                            var k = it.Corners[c].style;
                            bool l = c == 0 || c == 3, t = c < 2;
                            if (l) { k.left = -off - 4f; k.right = StyleKeyword.Auto; }
                            else { k.right = -off - 4f; k.left = StyleKeyword.Auto; }
                            if (t) { k.top = -off * 0.55f - 2f; k.bottom = StyleKeyword.Auto; }
                            else { k.bottom = -off * 0.55f - 2f; k.top = StyleKeyword.Auto; }
                            k.opacity = a;
                        }
                    }
                    if (it.Halo != null) it.Halo.style.opacity = 1f - 0.5f * Mathf.Clamp01(v.PlateAlpha);
                    break;
                }
            }
        }
    }
}
