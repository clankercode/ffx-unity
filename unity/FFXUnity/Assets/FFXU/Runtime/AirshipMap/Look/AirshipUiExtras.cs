// FFXU (lane B463b round 2, airship-map-design): what the owner asked for after the pick, on both takes. The airship
// tagged on the map: the game draws its own Fahrenheit (AirshipUiShip); we ring it, hang its name on a leader like the
// places' and send a brass pulse out from it when the screen opens and when it lands after a hop. Its tag glides over
// the game's row-by-row hops (a spring in board space, so a moving camera is followed exactly). The course: a bowed
// arc from the ship to the place under the cursor, dotted while browsing, dashed and drawn in from the ship when a place
// is chosen. The recent destinations (AirshipUiPrefs, our own file): a short list under the main one, keys 1-5 or a
// click choose one. The look chip (top right; V, the pad's north button or a click): glass or the minimal take, kept for
// next time by the board screen. Everything eases and settles: a still screen poses nothing.
#nullable enable
using System;
using FFXU.Runtime.AirshipMap;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal sealed partial class AirshipUiScreen
    {
        /// <summary>Raised when the player asks for the other look (V, the pad's north button, a click on the chip).</summary>
        public event Action? TakeSwitch;

        // ---- the ship ----
        /// <summary>The locator ring round the ship (panel units): outside the reticle's closed brackets.</summary>
        internal const float ShipRing = 24f;
        /// <summary>How fast the tag follows a hop (a critically damped spring, 1/s).</summary>
        internal const float ShipOmega = 7f;
        /// <summary>The pulse: waves this far apart (s), each living this long and reaching this radius.</summary>
        internal const float PulseGap = 0.5f, PulseLife = 1.05f, PulseRadius = 60f;
        internal const int PulseWaves = 3;
        /// <summary>The ring stack the game draws over its cursor (f110) rises this high over the board (field units).</summary>
        private const float RingStackTop = 18f;
        private static readonly LabelPose ShipHome = new LabelPose(26f, 62f, 1);
        private Mark? _ship;
        private readonly VisualElement?[] _pulse = new VisualElement?[2];
        private AirshipUiSpring _shipX, _shipZ;
        private bool _shipHopped, _pulsing;
        private Vector2 _shipTargetAt, _shipTopAt, _shipPlacedAt = new Vector2(-1e4f, -1e4f);
        private float _shipStepAt = -1f, _pulseStart = -100f, _shownAt;

        // ---- the course ----
        internal const float CourseDraw = 0.6f;
        private const int CourseSamples = 48;
        private UiPaint? _course;
        private LookTween _courseVis, _courseDraw;
        private Vector2 _cA, _cB, _retAt;
        private bool _retSeen;
        private float _cDrawn, _cAlpha, _cChosen, _cTotal;
        // lane B572: an end out of sight (off screen or under a panel) draws the course clipped, with an arrow and a
        // name at the edge it leaves by; with no part on screen, an arrow on the edge toward each end
        private bool _cShipIn, _cPlaceIn, _cSpan, _cEdgeShip, _cEdgePlace;
        private Vector2 _cEdgeShipAt, _cEdgeShipDir, _cEdgePlaceAt, _cEdgePlaceDir;
        private Label? _edgeShip, _edgePlace;
        private Vector3 _shipWorld;
        private bool _shipFound;
        private Color _courseColour, _courseUnder;
        private readonly Vector2[] _cPts = new Vector2[CourseSamples + 1];
        private readonly float[] _cLen = new float[CourseSamples + 1];

        // ---- recent destinations ----
        private const int RecentMax = AirshipUiPrefs.RecentMax;
        private static readonly Key[] DigitKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5 };
        private static readonly Key[] NumpadKeys = { Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5 };
        private VisualElement? _recentBox;
        private readonly VisualElement?[] _recentItem = new VisualElement?[RecentMax];
        private readonly Label?[] _recentName = new Label?[RecentMax];
        private readonly Label?[] _recentSub = new Label?[RecentMax];
        private readonly int[] _recentRow = new int[RecentMax];
        private readonly LookTween[] _recentLit = new LookTween[RecentMax];
        private int _recentCount, _recentVersion = -1, _recentCover = -1;
        private Rect _recentCoverAt;
        private float _recentHead, _recentRowH, _recentFoot;
        private Color _recentDim, _recentLitColour, _recentChosen, _recentBar;
        private LookTween _recentShow;

        // ---- the look chip ----
        private VisualElement? _chip, _chipHot;
        private LookTween _chipHover;
        private bool _chipOver;

        /// <summary>Cover anchors: from the top left, the bottom right or the top right of the screen.</summary>
        private const int AnchorTopLeft = 0, AnchorBottomRight = 1, AnchorTopRight = 2;

        // ================================================================== build

        /// <summary>The ship tag, the course, the recent list and the look chip in the take's look; after the take has
        /// built its list, marks and reticle (the course goes under the marks, the reticle stays on top).</summary>
        private void BuildExtras()
        {
            bool glass = Take == AirshipUiTake.Glass;
            _courseColour = glass ? UiArt.BrassLight : UiArt.Amber;
            _courseUnder = UiArt.A(UiArt.Night, 0.5f);
            _course = new UiPaint(PaintCourse);
            UiArt.Fill(_course);
            _mapLayer.Insert(0, _course);
            _edgeShip = EdgeLabel(glass);
            _edgePlace = EdgeLabel(glass);
            _mapLayer.Insert(1, _edgeShip);
            _mapLayer.Insert(2, _edgePlace);
            BuildShip(glass);
            if (glass) BuildRecentGlass(); else BuildRecentMinimal();
            BuildChip(glass);
        }

        /// <summary>Every extra value at rest (Build snaps the take's own values the same way).</summary>
        private void SnapExtras(float now)
        {
            _shownAt = now;
            _courseVis.Snap(0f);
            _courseDraw.Snap(1f);
            _chipHover.Snap(0f);
            _recentShow.Snap(0f);
            if (_ship != null) { _ship.Vis.Snap(0f); _ship.Swap.Snap(1f); }
            RefreshRecent();
            _recentShow.Snap(_recentCount > 0 ? 1f : 0f);
            for (int i = 0; i < RecentMax; i++) _recentLit[i].Snap(0f);
        }

        private void BuildShip(bool glass)
        {
            var place = new AirshipUiPlace
            {
                Bit = -1, Row = -1, Name = "Fahrenheit", LeaderAngle = ShipHome.Angle, LeaderLength = ShipHome.Length, Side = 1,
            };
            var m = new Mark { Place = place, DiamondR = ShipRing, Home = ShipHome };
            m.Root = UiArt.Box("ship");
            UiArt.At(m.Root, 0f, 0f, 0f, 0f);
            m.LeaderA = m.Home.Dir * (ShipRing + 4f);
            m.LeaderB = m.Home.End;
            m.LeaderC = m.Home.Elbow;
            Color line = glass ? UiArt.A(UiArt.BrassLight, 0.92f) : UiArt.A(UiArt.Amber, 0.9f);
            Color under = UiArt.A(UiArt.Night, 0.55f);

            // the pulse: two rings reused by the waves, each scaled out from the locator and faded
            for (int e = 0; e < 2; e++)
            {
                var ring = new UiPaint((p, r) => Ring(p, r.center, PulseRadius, line, 1.6f));
                UiArt.At(ring, -PulseRadius - 4f, -PulseRadius - 4f, 2f * PulseRadius + 8f, 2f * PulseRadius + 8f);
                ring.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50));
                ring.style.opacity = 0f;
                _pulse[e] = ring;
                m.Root.Add(ring);
            }
            m.Leader = Elbow(m, 1.5f, line, under, 4f);
            m.Root.Add(m.Leader);
            // the locator: a ring round the ship with four ticks, outside the reticle's brackets
            var locator = new UiPaint((p, r) =>
            {
                Vector2 c = r.center;
                Ring(p, c, ShipRing, under, 3.5f);
                Ring(p, c, ShipRing, line, 1.5f);
                p.lineCap = LineCap.Butt;
                for (int i = 0; i < 4; i++)
                {
                    var d = new Vector2(i == 1 ? 1f : i == 3 ? -1f : 0f, i == 0 ? -1f : i == 2 ? 1f : 0f);
                    p.strokeColor = under; p.lineWidth = 3.5f;
                    p.BeginPath(); p.MoveTo(c + d * (ShipRing + 1f)); p.LineTo(c + d * (ShipRing + 6f)); p.Stroke();
                    p.strokeColor = line; p.lineWidth = 1.5f;
                    p.BeginPath(); p.MoveTo(c + d * (ShipRing + 1f)); p.LineTo(c + d * (ShipRing + 6f)); p.Stroke();
                }
            });
            float box = 2f * ShipRing + 16f;
            UiArt.At(locator, -box * 0.5f, -box * 0.5f, box, box);
            m.Fill = locator;
            m.Root.Add(locator);

            m.Plate = UiArt.Box("ship-plate");
            m.Plate.style.position = Position.Absolute;
            m.Plate.style.left = m.LeaderC.x;
            m.Plate.style.top = m.LeaderC.y;
            m.Plate.style.flexDirection = FlexDirection.Row;
            m.Plate.style.alignItems = Align.Center;
            m.Plate.style.translate = new Translate(Length.Percent(0), Length.Percent(-50));
            m.Plate.style.transformOrigin = new TransformOrigin(Length.Percent(0), Length.Percent(50));
            if (glass) DressShipGlass(m); else DressShipMinimal(m);
            m.Root.Add(m.Plate);
            m.Root.style.opacity = 0f;
            // straight under the reticle (built with the take), so the reticle stays on top with no layer moved
            int reticleAt = _reticle == null ? -1 : _mapLayer.IndexOf(_reticle);
            if (reticleAt >= 0) _mapLayer.Insert(reticleAt, m.Root); else _mapLayer.Add(m.Root);
            _ship = m;
        }

        private static void DressShipGlass(Mark m)
        {
            var plate = m.Plate;
            plate.style.paddingLeft = 12f; plate.style.paddingRight = 12f;
            plate.style.paddingTop = 5f; plate.style.paddingBottom = 6f;
            var shadow = UiArt.Box();
            UiArt.Fill(shadow, 3f);
            shadow.style.translate = new Translate(0f, 3f);
            shadow.Add(UiArt.Glow(UiArt.A(UiArt.Night, 0.5f), 10f));
            plate.Add(shadow);
            var glow = UiArt.Box();
            UiArt.Fill(glow);
            glow.Add(UiArt.Glow(UiArt.A(UiArt.BrassLight, 0.22f), 10f));
            plate.Add(glow);
            var face = UiArt.Box();
            UiArt.Fill(face);
            UiArt.Radius(face, 4f);
            UiArt.Sheet(face, UiArt.Gradient(true, UiArt.A(GlassTop, 0.88f), UiArt.A(GlassLow, 0.94f)));
            UiArt.Border(face, 1f, UiArt.A(UiArt.Brass, 0.75f));
            face.style.borderTopColor = UiArt.A(UiArt.BrassLight, 0.95f);
            plate.Add(face);
            var tab = UiArt.Box();
            tab.style.position = Position.Absolute;
            tab.style.top = 4f; tab.style.bottom = 4f; tab.style.width = 3f;
            UiArt.Sheet(tab, UiArt.Gradient(true, UiArt.BrassLight, UiArt.Brass, UiArt.BrassDark));
            plate.Add(tab);
            m.Sided = l =>
            {
                tab.style.left = l ? StyleKeyword.Auto : 3f;
                tab.style.right = l ? 3f : StyleKeyword.Auto;
            };
            m.Sided(false);
            var glyph = ShipGlyph(UiArt.BrassLight, UiArt.A(UiArt.Ink, 0.7f));
            glyph.style.marginLeft = 2f;
            glyph.style.marginRight = 8f;
            plate.Add(glyph);
            m.Name = UiArt.Text("FAHRENHEIT", UiArt.BarlowBold, 14f, UiArt.BrassLight, 3f);
            UiArt.Shadow(m.Name, 4f, 0.7f);
            plate.Add(m.Name);
        }

        private static void DressShipMinimal(Mark m)
        {
            var plate = m.Plate;
            plate.style.paddingLeft = 6f; plate.style.paddingRight = 6f;
            plate.style.paddingTop = 2f; plate.style.paddingBottom = 4f;
            var glow = UiArt.Box();
            UiArt.Fill(glow, 4f);
            glow.Add(UiArt.Glow(UiArt.A(UiArt.Night, 0.5f), 14f));
            plate.Add(glow);
            var glyph = ShipGlyph(UiArt.Amber, UiArt.A(UiArt.Night, 0.8f));
            glyph.style.marginRight = 7f;
            plate.Add(glyph);
            m.Name = UiArt.Text("FAHRENHEIT", UiArt.BarlowBold, 14f, UiArt.Amber, 3.5f);
            UiArt.Shadow(m.Name, 6f, 0.95f);
            plate.Add(m.Name);
        }

        /// <summary>A small airship: a lens-shaped hull, its fins and a gondola, pointing right.</summary>
        private static UiPaint ShipGlyph(Color fill, Color edge)
        {
            var e = new UiPaint((p, r) =>
            {
                float w = r.width, h = r.height, cy = h * 0.42f;
                p.BeginPath();
                p.MoveTo(new Vector2(3f, cy));
                p.BezierCurveTo(new Vector2(6f, cy - 5.5f), new Vector2(w - 5f, cy - 5f), new Vector2(w - 0.5f, cy));
                p.BezierCurveTo(new Vector2(w - 5f, cy + 5f), new Vector2(6f, cy + 5.5f), new Vector2(3f, cy));
                p.ClosePath();
                p.fillColor = fill; p.Fill();
                p.strokeColor = edge; p.lineWidth = 1f; p.Stroke();
                p.BeginPath();
                p.MoveTo(new Vector2(4.5f, cy - 1.5f)); p.LineTo(new Vector2(0.5f, cy - 5.5f)); p.LineTo(new Vector2(2.5f, cy));
                p.LineTo(new Vector2(0.5f, cy + 5.5f)); p.LineTo(new Vector2(4.5f, cy + 1.5f)); p.ClosePath();
                p.fillColor = fill; p.Fill();
                p.BeginPath();
                p.MoveTo(new Vector2(w * 0.42f, cy + 3.5f)); p.LineTo(new Vector2(w * 0.68f, cy + 3.5f));
                p.LineTo(new Vector2(w * 0.62f, h - 1f)); p.LineTo(new Vector2(w * 0.48f, h - 1f)); p.ClosePath();
                p.fillColor = fill; p.Fill();
            });
            e.style.width = 24f;
            e.style.height = 14f;
            e.style.flexShrink = 0f;
            return e;
        }

        private void BuildRecentGlass()
        {
            const float x = 48f, y = 812f, w = 404f;
            _recentHead = 38f;
            _recentRowH = 30f;
            _recentFoot = 10f;
            _recentDim = UiArt.A(UiArt.Silver, 0.82f);
            _recentLitColour = UiArt.White;
            _recentChosen = UiArt.BrassLight;
            _recentBar = UiArt.Hex("#7aa2f0");
            var panel = GlassPanel(x, y, w, _recentHead + _recentFoot + _recentRowH, brass: true);
            _recentBox = panel;
            var head = UiArt.Text("RECENT", UiArt.Barlow, 13f, UiArt.A(UiArt.BrassLight, 0.92f), 3.5f);
            UiArt.At(head, 20f, 12f, 0f, 0f);
            panel.Add(head);
            var rule = UiArt.Box();
            UiArt.At(rule, 92f, 20f, w - 112f, 1f);
            UiArt.Sheet(rule, UiArt.Gradient(false, UiArt.A(UiArt.Brass, 0.6f), UiArt.A(UiArt.Brass, 0f)));
            panel.Add(rule);
            for (int i = 0; i < RecentMax; i++)
            {
                var item = UiArt.Box("recent-" + i);
                UiArt.At(item, 8f, _recentHead + i * _recentRowH, w - 16f, _recentRowH);
                UiArt.Radius(item, 4f);
                item.style.flexDirection = FlexDirection.Row;
                item.style.alignItems = Align.Center;
                item.style.paddingLeft = 12f;
                item.style.paddingRight = 14f;
                var cap = KeyCap((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), UiArt.White,
                    UiArt.A(UiArt.Silver, 0.5f), UiArt.A(UiArt.Night, 0.6f), UiArt.LatoBold, 12f);
                cap.style.flexShrink = 0f;
                item.Add(cap);
                var name = UiArt.Text("", UiArt.LatoSemi, 18f, _recentDim, 0.2f);
                UiArt.Shadow(name, 4f, 0.6f);
                name.style.marginLeft = 12f;
                name.style.flexShrink = 1f;
                item.Add(name);
                var gap = UiArt.Box();
                gap.style.flexGrow = 1f;
                item.Add(gap);
                var sub = UiArt.Text("", UiArt.Barlow, 12f, UiArt.A(UiArt.Silver, 0.6f), 2f);
                sub.style.flexShrink = 0f;
                item.Add(sub);
                panel.Add(item);
                _recentItem[i] = item;
                _recentName[i] = name;
                _recentSub[i] = sub;
            }
            _uiLayer.Add(panel);
            _recentCoverAt = new Rect(x - 8f, y - 8f, w + 16f, 0f);
            _recentCover = _covers.Count;
            _covers.Add((Offscreen, AnchorTopLeft));
        }

        private void BuildRecentMinimal()
        {
            const float x = 40f, y = 768f, w = 420f;
            _recentHead = 42f;
            _recentRowH = 30f;
            _recentFoot = 6f;
            _recentDim = UiArt.A(UiArt.White, 0.58f);
            _recentLitColour = UiArt.White;
            _recentChosen = UiArt.Amber;
            _recentBar = UiArt.White;
            var box = UiArt.Box("recent");
            UiArt.At(box, x, y, w, _recentHead + _recentFoot + _recentRowH);
            _recentBox = box;
            var head = UiArt.Text("RECENT", UiArt.Barlow, 13f, UiArt.A(UiArt.White, 0.72f), 6f);
            UiArt.Shadow(head, 6f, 0.8f);
            UiArt.At(head, 24f, 6f, 0f, 0f);
            box.Add(head);
            var rule = UiArt.Box();
            UiArt.At(rule, 24f, 30f, 44f, 1f);
            rule.style.backgroundColor = UiArt.A(UiArt.White, 0.6f);
            box.Add(rule);
            for (int i = 0; i < RecentMax; i++)
            {
                var item = UiArt.Box("recent-" + i);
                UiArt.At(item, 0f, _recentHead + i * _recentRowH, w, _recentRowH);
                item.style.flexDirection = FlexDirection.Row;
                item.style.alignItems = Align.Center;
                item.style.paddingLeft = 24f;
                var digit = UiArt.Text((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), UiArt.BarlowBold, 14f,
                    UiArt.A(UiArt.Amber, 0.9f), 1f);
                UiArt.Shadow(digit, 5f, 0.85f);
                digit.style.width = 18f;
                digit.style.flexShrink = 0f;
                item.Add(digit);
                var name = UiArt.Text("", UiArt.Lato, 19f, _recentDim, 0.3f);
                UiArt.Shadow(name, 6f, 0.8f);
                name.style.marginLeft = 8f;
                item.Add(name);
                box.Add(item);
                _recentItem[i] = item;
                _recentName[i] = name;
            }
            _uiLayer.Add(box);
            _recentCoverAt = new Rect(x - 4f, y - 2f, w + 12f, 0f);
            _recentCover = _covers.Count;
            _covers.Add((Offscreen, AnchorTopLeft));
        }

        private static readonly Rect Offscreen = new Rect(-10000f, -10000f, 0f, 0f);

        private void BuildChip(bool glass)
        {
            const float w = 236f, h = 38f, right = 48f, top = 44f;
            VisualElement chip;
            Color on = glass ? UiArt.BrassLight : UiArt.Amber;
            Color off = glass ? UiArt.A(UiArt.Silver, 0.6f) : UiArt.A(UiArt.White, 0.55f);
            if (glass)
            {
                chip = GlassPanel(0f, 0f, w, h, brass: false);
                _chipHot = UiArt.Box();
                UiArt.Fill(_chipHot);
                UiArt.Radius(_chipHot, 7f);
                UiArt.Border(_chipHot, 1f, UiArt.A(UiArt.BrassLight, 0.95f));
            }
            else
            {
                chip = UiArt.Box("look");
                var blob = UiArt.Box();
                UiArt.At(blob, -60f, -40f, w + 120f, h + 80f);
                UiArt.Sheet(blob, UiArt.Shade());
                blob.style.unityBackgroundImageTintColor = UiArt.A(UiArt.Night, 0.5f);
                chip.Add(blob);
                _chipHot = UiArt.Box();
                _chipHot.style.position = Position.Absolute;
                _chipHot.style.left = 18f; _chipHot.style.right = 18f; _chipHot.style.bottom = 2f; _chipHot.style.height = 1f;
                _chipHot.style.backgroundColor = UiArt.White;
            }
            _chipHot.style.opacity = 0f;
            chip.Add(_chipHot);
            AtTopRight(chip, right, top, w, h);
            var row = UiArt.Box();
            UiArt.Fill(row);
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.justifyContent = Justify.Center;
            var cap = KeyCap("V", UiArt.White, UiArt.A(glass ? UiArt.Silver : UiArt.White, glass ? 0.5f : 0.35f),
                UiArt.A(UiArt.Night, glass ? 0.6f : 0.25f), UiArt.LatoBold, 12f);
            cap.style.marginRight = 12f;
            row.Add(cap);
            row.Add(ChipWord("GLASS", Take == AirshipUiTake.Glass ? on : off, glass));
            var sep = UiArt.Box();
            sep.style.width = 0f; sep.style.height = 0f;
            sep.style.marginLeft = 12f; sep.style.marginRight = 12f;
            sep.Add(DiamondShape(3f, off, Color.clear, 0f));
            row.Add(sep);
            row.Add(ChipWord("MINIMAL", Take == AirshipUiTake.Readout ? on : off, glass));
            chip.Add(row);
            _chip = chip;
            _uiLayer.Add(chip);
            _covers.Add((new Rect(right - 8f, top - 8f, w + 16f, h + 16f), AnchorTopRight));
        }

        private static Label ChipWord(string word, Color colour, bool glass)
        {
            var l = UiArt.Text(word, UiArt.BarlowBold, 14f, colour, 2.5f);
            UiArt.Shadow(l, glass ? 4f : 6f, glass ? 0.6f : 0.9f);
            l.style.flexShrink = 0f;
            return l;
        }

        /// <summary>Absolute, held to the panel's right and top edges.</summary>
        private static void AtTopRight(VisualElement e, float right, float top, float width, float height)
        {
            e.style.position = Position.Absolute;
            e.style.left = StyleKeyword.Auto; e.style.bottom = StyleKeyword.Auto;
            e.style.right = right; e.style.top = top; e.style.width = width; e.style.height = height;
        }

        // ================================================================== input

        /// <summary>The look switch (V, the pad's north button, a click on the chip). Not while a pick is in flight.</summary>
        internal void SwitchKey()
        {
            if (Locked) return;
            TakeSwitch?.Invoke();
        }

        /// <summary>Recent destination <paramref name="i"/> (0-based; keys 1-5): chosen as a click would; again flies.</summary>
        internal void RecentKey(int i)
        {
            if (Locked || (uint)i >= (uint)_recentCount) return;
            KeysMove();
            int fly = Cursor.Click(_recentRow[i]);
            if (fly >= 0) Flown?.Invoke(fly);
        }

        private void ReadExtraKeys(Keyboard? kb, Gamepad? pad)
        {
            if (kb != null)
            {
                if (kb.vKey.wasPressedThisFrame) SwitchKey();
                for (int i = 0; i < RecentMax; i++)
                    if (kb[DigitKeys[i]].wasPressedThisFrame || kb[NumpadKeys[i]].wasPressedThisFrame) RecentKey(i);
            }
            if (pad != null && pad.buttonNorth.wasPressedThisFrame) SwitchKey();
        }

        /// <summary>The recent row under <paramref name="p"/> (its list row), -1 for none; <paramref name="inBox"/> is
        /// true over the recent list's box at all.</summary>
        private int RecentAt(Vector2 p, out bool inBox)
        {
            inBox = false;
            if (_recentBox == null || _recentCount == 0 || !_recentBox.worldBound.Contains(p)) return -1;
            inBox = true;
            for (int i = 0; i < _recentCount; i++)
                if (_recentItem[i] is { } item && item.worldBound.Contains(p)) return _recentRow[i];
            return -1;
        }

        private bool OverChip(Vector2 p) => _chip != null && _chip.worldBound.Contains(p);

        private void ChipHover(Vector2 p)
        {
            bool over = !Locked && OverChip(p);
            if (over == _chipOver) return;
            _chipOver = over;
            To(ref _chipHover, over ? 1f : 0f, Now, over ? 0.14f : 0.22f, LookCurve.OutCubic, snap: false);
            _dirty = true;
        }

        // ================================================================== recent destinations

        /// <summary>The recent rows again from the kept list (those the game's list has), the box sized to them and its
        /// cover moved; the labels are placed again round it.</summary>
        private void RefreshRecent()
        {
            if (_recentBox == null) return;
            _recentVersion = AirshipUiPrefs.Version;
            var kept = AirshipUiPrefs.Recent;
            int n = 0;
            for (int k = 0; k < kept.Count && n < RecentMax; k++)
            {
                int row = AirshipUiBoardScreen.RowOfDest(Rows, kept[k]);
                if (row < 0) continue;
                _recentRow[n] = row;
                if (_recentName[n] is { } name) name.text = Rows[row].Name;
                if (_recentSub[n] is { } sub) sub.text = Rows[row].HasUv ? UiArt.Grid(Rows[row].Uv) : "";
                n++;
            }
            for (int i = 0; i < RecentMax; i++)
                if (_recentItem[i] is { } item) item.style.display = i < n ? DisplayStyle.Flex : DisplayStyle.None;
            _recentCount = n;
            float h = _recentHead + _recentFoot + Mathf.Max(1, n) * _recentRowH;
            _recentBox.style.height = h;
            var cover = _recentCoverAt;
            cover.height = h + 16f;
            if (_recentCover >= 0) _covers[_recentCover] = (n > 0 ? cover : Offscreen, AnchorTopLeft);
            To(ref _recentShow, n > 0 ? 1f : 0f, Now, n > 0 ? ShowIn : ShowOut, LookCurve.OutCubic, snap: false);
            _labelsPending = true;
            _dirty = true;
            SetRecentLit(Now, snap: true);
        }

        private void SetRecentLit(float now, bool snap)
        {
            for (int i = 0; i < _recentCount; i++)
            {
                bool lit = _recentRow[i] == Cursor.Index;
                To(ref _recentLit[i], lit ? 1f : 0f, now, lit ? HoverIn : HoverOut, LookCurve.OutCubic, snap);
            }
        }

        // ================================================================== the ship, per frame

        /// <summary>
        /// Where the game's airship stands: found among the snapshot's actors, projected through the game's camera, and
        /// shown while it is in front, on the screen and clear of the panels. A new spot (the game's cursor hopped) is
        /// the tag's spring target; the labels are placed again when it moved far enough to matter.
        /// </summary>
        private void UpdateShip(float now)
        {
            var m = _ship;
            if (m == null || (!Shown && _shown.Settled(now))) return;
            var cam = StateView3D.ClassicCamera;
            var actors = GameHost.Instance is { Started: true } h ? h.View.Current?.Actors : null;
            Vector3 world = default;
            Vector2 p = default;
            bool have = cam != null && AirshipUiShip.Find(actors, out _, out world);
            // off screen too: the course points to it from the screen's edge
            _shipFound = have;
            if (have) _shipWorld = world;
            bool found = have && ToPanelWorld(cam!, world, out p) && OnScreen(p, PanelSize, ShipRing)
                && !UnderCover(p, ShipRing * 0.5f);
            if (found)
            {
                bool fresh = m.Vis.Target < 0.5f && m.Vis.Value(now) < 0.02f;
                if (fresh)
                {
                    _shipX.Snap(world.x);
                    _shipZ.Snap(world.z);
                    _shipHopped = false;
                }
                else if (Mathf.Abs(world.x - _shipX.Target) > 1e-3f || Mathf.Abs(world.z - _shipZ.Target) > 1e-3f)
                {
                    // a tag at rest starts its glide now, not from when it was last posed
                    if (_shipX.Settled && _shipZ.Settled) _shipStepAt = now;
                    if (new Vector2(world.x - _shipX.Value, world.z - _shipZ.Value).sqrMagnitude > 1f) _shipHopped = true;
                    _shipX.Target = world.x;
                    _shipZ.Target = world.z;
                    _dirty = true;
                }
                _shipTargetAt = p;
                if (!ToPanelWorld(cam!, new Vector3(world.x, RingStackTop, world.z), out _shipTopAt)) _shipTopAt = p;
                if ((p - _shipPlacedAt).sqrMagnitude > 12f * 12f) _labelsPending = true;
            }
            if (found != m.Clear)
            {
                m.Clear = m.Front = found;
                To(ref m.Vis, found ? 1f : 0f, now, found ? HoverIn : HoverOut, LookCurve.OutCubic, snap: false);
                if (found && now - _shownAt < 1.5f) StartPulse(now);
                _labelsPending = true;
                _dirty = true;
            }
        }

        /// <summary>The screen opens: the ship is found afresh (its tag snaps to it and pulses once it is seen).</summary>
        private void ShipAnew(float now)
        {
            _shownAt = now;
            var m = _ship;
            if (m == null) return;
            m.Vis.Snap(0f);
            m.Clear = m.Front = false;
            m.Shown = m.Want = AirshipUiLabels.None;
            m.Swapping = false;
            _shipStepAt = -1f;
            _labelsPending = true;
        }

        private void StartPulse(float now)
        {
            _pulseStart = now;
            _pulsing = true;
            _dirty = true;
        }

        /// <summary>The ship's tag, before the places' labels (they keep clear of it): clear of the panels, the places'
        /// diamonds and the game's ring stack over the ship; then its ring and plate join what the labels avoid.</summary>
        private void PlaceShipLabel(float now, Rect screen, ref int n, ref bool pending)
        {
            var m = _ship;
            if (m == null || !m.Clear) return;
            Vector2 size = m.Plate.layout.size;
            if (!(size.x > 1f) || !(size.y > 1f)) { pending = true; return; }
            Vector2 at = _shipTargetAt;
            // the game's rings stand over the ship: no label hangs across them
            float x0 = Mathf.Min(at.x, _shipTopAt.x) - 16f, x1 = Mathf.Max(at.x, _shipTopAt.x) + 16f;
            _avoid[n++] = new Rect(x0, _shipTopAt.y - 6f, x1 - x0, Mathf.Max(0f, at.y - _shipTopAt.y) + 6f);
            int want = AirshipUiLabels.Choose(at, size, m.Home, m.Want, screen, _avoid, n);
            if (m.Shown == AirshipUiLabels.None)
            {
                m.Shown = m.Want = want;
                ApplyPose(m);
            }
            else if (want != m.Want)
            {
                m.Want = want;
                if (!m.Swapping && want != m.Shown) StartSwap(m, now);
            }
            _shipPlacedAt = at;
            float r = ShipRing + 6f;
            _avoid[n++] = new Rect(at.x - r, at.y - r, 2f * r, 2f * r);
            _avoid[n++] = AirshipUiLabels.PoseOf(m.Want, m.Home).Plate(at, size);
        }

        /// <summary>The ship's tag clear of the screen's edges, the panels and the places' labels (self-test).</summary>
        private bool ShipLabelClear(Rect screen, Vector2 panel, out string why)
        {
            why = "";
            var s = _ship;
            if (s == null || !s.Clear || s.Swapping || s.Shown == AirshipUiLabels.None) return true;
            Rect a = PlateNow(s);
            if (!(a.width > 0f)) return true;
            if (a.xMin < 0f || a.yMin < 0f || a.xMax > screen.xMax || a.yMax > screen.yMax)
            {
                why = "the ship's tag leaves the screen at " + a;
                return false;
            }
            for (int c = 0; c < _covers.Count; c++)
                if (CoverAt(c, panel).Overlaps(a))
                {
                    why = "the ship's tag is under panel " + c + " (" + CoverAt(c, panel) + ") at " + a;
                    return false;
                }
            foreach (var o in _marks)
            {
                if (!o.Clear || o.Swapping || o.Shown == AirshipUiLabels.None || o.LabelVis.Value(Now) <= 0.02f) continue;
                if (PlateNow(o).Overlaps(a))
                {
                    why = "the ship's tag and " + o.Place.Name + "'s label overlap";
                    return false;
                }
            }
            return true;
        }

        // ================================================================== motion

        private void RetargetExtras(float now, bool snap, int chosen, bool choiceChanged)
        {
            if (choiceChanged && chosen >= 0)
            {
                // a new course is drawn out from the ship
                if (snap) _courseDraw.Snap(1f);
                else
                {
                    _courseDraw.Snap(0f);
                    _courseDraw.To(1f, now, CourseDraw, LookCurve.InOutCubic);
                }
            }
            if (choiceChanged && _help != null) _help.text = HelpFor(chosen);
            SetRecentLit(now, snap);
        }

        private bool MovingExtras(float now)
        {
            if (_ship != null && (!_shipX.Settled || !_shipZ.Settled || !_ship.Vis.Settled(now) || _ship.Swapping || _pulsing))
                return true;
            if (!_courseVis.Settled(now) || !_courseDraw.Settled(now) || !_chipHover.Settled(now) || !_recentShow.Settled(now))
                return true;
            for (int i = 0; i < _recentCount; i++) if (!_recentLit[i].Settled(now)) return true;
            return false;
        }

        private void PoseExtras(float now, float chosen)
        {
            PoseShip(now);
            PoseCourse(now, chosen);
            if (_chipHot != null) _chipHot.style.opacity = Mathf.Clamp01(_chipHover.Value(now));
            if (_recentBox != null)
            {
                float show = Mathf.Clamp01(_recentShow.Value(now));
                _recentBox.style.opacity = show;
                _recentBox.style.display = show > 0f || _recentCount > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                for (int i = 0; i < _recentCount; i++)
                {
                    float lit = Mathf.Clamp01(_recentLit[i].Value(now));
                    Color c = Color.Lerp(_recentDim, _recentLitColour, lit);
                    if (_recentRow[i] == Cursor.Chosen) c = Color.Lerp(c, _recentChosen, chosen);
                    if (_recentName[i] is { } name) name.style.color = c;
                    if (_recentItem[i] is { } item && Take == AirshipUiTake.Glass)
                        item.style.backgroundColor = UiArt.A(_recentBar, 0.2f * lit);
                }
            }
        }

        private void PoseShip(float now)
        {
            var m = _ship;
            if (m == null) return;
            float dt = _shipStepAt < 0f ? 0f : Mathf.Clamp(now - _shipStepAt, 0f, 0.1f);
            _shipStepAt = now;
            _shipX.Step(ShipOmega, dt);
            _shipZ.Step(ShipOmega, dt);
            if (_shipX.Settled && _shipZ.Settled)
            {
                // land exactly (the spring's rest test leaves a sliver)
                _shipX.Snap(_shipX.Target);
                _shipZ.Snap(_shipZ.Target);
                if (_shipHopped) { _shipHopped = false; StartPulse(now); }
            }
            bool seen = _cam != null && ToPanelWorld(_cam, new Vector3(_shipX.Value, AirshipUiShip.Height, _shipZ.Value), out m.At);
            if (seen) m.Root.style.translate = new Translate(m.At.x, m.At.y);
            m.Root.style.opacity = seen ? Mathf.Clamp01(m.Vis.Value(now)) : 0f;
            float label = SwapStep(m, now, checkBlocking: false);
            m.Plate.style.opacity = label;
            m.Leader.style.opacity = label;

            float t = now - _pulseStart;
            _pulsing = t >= 0f && t < (PulseWaves - 1) * PulseGap + PulseLife;
            for (int e = 0; e < 2; e++)
            {
                var ring = _pulse[e];
                if (ring == null) continue;
                float u = -1f;
                for (int k = e; k < PulseWaves; k += 2)
                {
                    float w = (t - k * PulseGap) / PulseLife;
                    if (w >= 0f && w < 1f) u = w;
                }
                if (u < 0f) { ring.style.opacity = 0f; continue; }
                float grow = LookEase.Apply(LookCurve.OutCubic, u);
                float s = Mathf.Lerp(ShipRing / PulseRadius, 1f, grow);
                ring.style.scale = new Scale(new Vector2(s, s));
                ring.style.opacity = (1f - u) * (1f - u) * 0.85f;
            }
        }

        /// <summary>The course's ends, how much is drawn and how bright, onto its painter (repainted only on a change).
        /// An end out of sight still draws the course (lane B572), clipped to the screen with an arrow at its edge.</summary>
        private void PoseCourse(float now, float chosen)
        {
            if (_course == null) return;
            var s = _ship;
            float gap = 2f * ShipRing + 30f;
            bool shipIn = s != null && s.Clear;
            Vector2 shipAt = default;
            bool shipKnown = s != null && (shipIn || (_shipFound && _cam != null && ToPanelWorld(_cam, _shipWorld, out shipAt)));
            if (shipIn) shipAt = s!.At;
            int row = Cursor.Index;
            // in sight, the reticle (eased between rows); out of sight the reticle stays where it was seen last, so
            // the row's own board point
            bool placeIn = _retAlpha.Target > 0.5f && _retSeen;
            Vector2 placeAt = _retAt;
            bool placeKnown = placeIn || ((uint)row < (uint)Rows.Length && Rows[row].HasUv && _cam != null
                && ToPanel(_cam, Rows[row].Uv, out placeAt));
            bool want = AirshipUiCourse.Wanted(shipKnown, placeKnown, shipIn, placeIn, shipAt, placeAt, gap);
            if (want != _courseVis.Target > 0.5f)
                To(ref _courseVis, want ? 1f : 0f, now, want ? HoverIn : HoverOut, LookCurve.OutCubic, snap: false);
            Vector2 a = _cA, b = _cB;
            bool aIn = _cShipIn, bIn = _cPlaceIn;
            if (want) { a = shipAt; b = placeAt; aIn = shipIn; bIn = placeIn; }
            float alpha = Mathf.Clamp01(_courseVis.Value(now)) * (0.6f + 0.4f * chosen);
            float drawn = Mathf.Clamp01(_courseDraw.Value(now));
            bool geometry = (a - _cA).sqrMagnitude >= 0.01f || (b - _cB).sqrMagnitude >= 0.01f || aIn != _cShipIn
                || bIn != _cPlaceIn;
            if (want) SetEdgeNames(row);
            if (!geometry && Mathf.Abs(alpha - _cAlpha) < 0.002f && Mathf.Abs(drawn - _cDrawn) < 0.002f
                && Mathf.Abs(chosen - _cChosen) < 0.002f) return;
            _cA = a;
            _cB = b;
            _cShipIn = aIn;
            _cPlaceIn = bIn;
            _cAlpha = alpha;
            _cDrawn = drawn;
            _cChosen = chosen;
            if (geometry) LayCourse();
            PoseEdge(_edgeShip, _cEdgeShip, _cEdgeShipAt, _cEdgeShipDir);
            PoseEdge(_edgePlace, _cEdgePlace, _cEdgePlaceAt, _cEdgePlaceDir);
            _course.MarkDirtyRepaint();
        }

        /// <summary>The course's samples between its ends, clipped to the screen where an end is out of sight, and the
        /// edge arrows' points and directions.</summary>
        private void LayCourse()
        {
            var panel = PanelSize;
            var screen = new Rect(EdgeInset, EdgeInset, panel.x - 2f * EdgeInset, panel.y - 2f * EdgeInset);
            Vector2 a = _cA, b = _cB, mid = screen.center;
            // an end screens away is brought in along its line from the middle: the arc keeps its way across this screen
            var far = new Rect(screen.x - 3f * screen.width, screen.y - 3f * screen.height, 7f * screen.width, 7f * screen.height);
            if (!_cShipIn) a = AirshipUiCourse.Exit(far, mid, a);
            if (!_cPlaceIn) b = AirshipUiCourse.Exit(far, mid, b);
            Vector2 c = AirshipUiCourse.Control(a, b, AirshipUiCourse.Bow);
            float t0 = 0f, t1 = 1f;
            bool any = (_cShipIn && _cPlaceIn) || AirshipUiCourse.Clip(a, c, b, screen, out t0, out t1);
            _cEdgeShip = !_cShipIn;
            _cEdgePlace = !_cPlaceIn;
            _cSpan = false;
            _cTotal = 0f;
            if (!any)
            {
                // nothing of it on screen: an arrow on the edge toward each end
                _cEdgeShipAt = AirshipUiCourse.Exit(screen, mid, a);
                _cEdgeShipDir = (a - mid).normalized;
                _cEdgePlaceAt = AirshipUiCourse.Exit(screen, mid, b);
                _cEdgePlaceDir = (b - mid).normalized;
                return;
            }
            // an end under a panel: its arrow steps back along the course to where the map shows
            if (!_cPlaceIn) t1 = OffCover(a, c, b, t1, t0);
            if (!_cShipIn) t0 = OffCover(a, c, b, t0, t1);
            _cPts[0] = AirshipUiCourse.At(a, c, b, t0);
            _cLen[0] = 0f;
            for (int i = 1; i <= CourseSamples; i++)
            {
                _cPts[i] = AirshipUiCourse.At(a, c, b, Mathf.Lerp(t0, t1, i / (float)CourseSamples));
                _cTotal += Vector2.Distance(_cPts[i - 1], _cPts[i]);
                _cLen[i] = _cTotal;
            }
            _cSpan = _cTotal > 1f;
            Vector2 headA = AirshipUiCourse.At(a, c, b, Mathf.Max(0f, t0 - 0.01f)) - _cPts[0];
            Vector2 headB = AirshipUiCourse.At(a, c, b, Mathf.Min(1f, t1 + 0.01f)) - _cPts[CourseSamples];
            _cEdgeShipAt = _cPts[0];
            _cEdgeShipDir = headA.sqrMagnitude > 1e-6f ? headA.normalized : (a - b).normalized;
            _cEdgePlaceAt = _cPts[CourseSamples];
            _cEdgePlaceDir = headB.sqrMagnitude > 1e-6f ? headB.normalized : (b - a).normalized;
        }

        /// <summary>From the course's end at <paramref name="tEnd"/> toward <paramref name="tOther"/>, the first t whose
        /// point is clear of the take's panels (the end itself when none is).</summary>
        private float OffCover(Vector2 a, Vector2 c, Vector2 b, float tEnd, float tOther)
        {
            for (int k = 0; k <= 64; k++)
            {
                float t = Mathf.Lerp(tEnd, tOther, k / 64f);
                if (!UnderCover(AirshipUiCourse.At(a, c, b, t), 14f)) return t;
            }
            return tEnd;
        }

        /// <summary>A name at the course's edge arrow (the ship's or the place's), in the take's look.</summary>
        private static Label EdgeLabel(bool glass)
        {
            var l = glass
                ? UiArt.Text("", UiArt.BarlowBold, 13f, UiArt.BrassLight, 2.5f)
                : UiArt.Text("", UiArt.BarlowBold, 13f, UiArt.Amber, 3f);
            UiArt.Shadow(l, glass ? 5f : 6f, glass ? 0.8f : 0.95f);
            l.style.position = Position.Absolute;
            l.style.opacity = 0f;
            l.style.display = DisplayStyle.None;
            return l;
        }

        private void SetEdgeNames(int row)
        {
            if (_edgePlace != null && (uint)row < (uint)Rows.Length && !ReferenceEquals(_edgePlace.text, Rows[row].Name))
                _edgePlace.text = Rows[row].Name;
            if (_edgeShip != null && _ship != null && !ReferenceEquals(_edgeShip.text, _ship.Name.text))
                _edgeShip.text = _ship.Name.text;
        }

        /// <summary>An edge name just inside its arrow, on the screen's side of it.</summary>
        private void PoseEdge(Label? l, bool on, Vector2 at, Vector2 dir)
        {
            if (l == null) return;
            float alpha = on ? _cAlpha : 0f;
            l.style.display = alpha > 0.004f ? DisplayStyle.Flex : DisplayStyle.None;
            l.style.opacity = alpha;
            if (!on) return;
            Vector2 p = at - dir * 20f;
            l.style.left = p.x;
            l.style.top = p.y;
            // the name hangs on the screen's side of its arrow, and away from a near side edge
            float wide = PanelSize.x;
            float px = dir.x > 0.35f || p.x > wide - 160f ? -100f : dir.x < -0.35f || p.x < 160f ? 0f : -50f;
            float py = dir.y > 0.35f ? -100f : dir.y < -0.35f ? 0f : -50f;
            l.style.translate = new Translate(Length.Percent(px), Length.Percent(py));
        }

        // ================================================================== the course's painter

        private void PaintCourse(Painter2D p, Rect r)
        {
            if (!(_cAlpha > 0.004f) || !(_cDrawn > 0.001f)) return;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            if (_cEdgeShip) EdgeArrow(p, _cEdgeShipAt, _cEdgeShipDir, _cAlpha);
            if (_cEdgePlace) EdgeArrow(p, _cEdgePlaceAt, _cEdgePlaceDir, _cAlpha);
            if (!_cSpan) return;
            float total = _cTotal;
            // an end in sight leaves room for the ship's ring or the reticle; one at the edge for its arrow
            float s0 = _cShipIn ? ShipRing + 6f : 12f, s1 = _cPlaceIn ? total - 22f : total - 12f;
            if (s1 - s0 < 10f) return;
            // browsing: a dotted line the whole way; chosen: dashes drawn out from the ship (the two cross-fade)
            float dots = _cAlpha * (1f - _cChosen), dashes = _cAlpha * _cChosen;
            if (dots > 0.004f) Course(p, s0, s1, 1.2f, 8f, 2.8f, dots);
            if (dashes > 0.004f)
            {
                float end = s0 + (s1 - s0) * Mathf.Clamp01(_cDrawn);
                Course(p, s0, end, 11f, 7f, 2.4f, dashes);
                // a chevron at the place's end, pointing along the course, once the dashes reach it
                float tipAlpha = _cPlaceIn ? dashes * Mathf.Clamp01((_cDrawn - 0.85f) / 0.15f) : 0f;
                if (tipAlpha > 0.004f)
                {
                    Vector2 tip = PointAt(s1 + 6f), back = PointAt(s1 - 4f);
                    Vector2 d = (tip - back).normalized, n = new Vector2(-d.y, d.x);
                    for (int pass = 0; pass < 2; pass++)
                    {
                        p.strokeColor = pass == 0 ? UiArt.A(_courseUnder, _courseUnder.a * tipAlpha) : UiArt.A(_courseColour, tipAlpha);
                        p.lineWidth = pass == 0 ? 4.9f : 2.4f;
                        p.BeginPath();
                        p.MoveTo(tip - d * 7f + n * 5.5f);
                        p.LineTo(tip);
                        p.LineTo(tip - d * 7f - n * 5.5f);
                        p.Stroke();
                    }
                }
            }
        }

        /// <summary>The arrow at the screen's edge where the course leaves for an end out of sight: a filled head
        /// pointing on along the course.</summary>
        private void EdgeArrow(Painter2D p, Vector2 tip, Vector2 d, float alpha)
        {
            if (!(d.sqrMagnitude > 0.5f)) return;
            Vector2 n = new Vector2(-d.y, d.x);
            Vector2 l = tip - d * 13f + n * 8f, rr = tip - d * 13f - n * 8f, notch = tip - d * 8f;
            p.fillColor = UiArt.A(_courseColour, alpha);
            p.strokeColor = UiArt.A(_courseUnder, _courseUnder.a * alpha);
            p.lineWidth = 2.5f;
            p.BeginPath();
            p.MoveTo(tip);
            p.LineTo(l);
            p.LineTo(notch);
            p.LineTo(rr);
            p.ClosePath();
            p.Stroke();
            p.Fill();
        }

        /// <summary>One stroke of the course from <paramref name="s0"/> to <paramref name="s1"/> along it, in
        /// <paramref name="on"/>/<paramref name="off"/> dashes, with a darker line under it.</summary>
        private void Course(Painter2D p, float s0, float s1, float on, float off, float width, float alpha)
        {
            p.strokeColor = UiArt.A(_courseUnder, _courseUnder.a * alpha);
            p.lineWidth = width + 2.5f;
            Dashes(p, s0, s1, on, off);
            p.Stroke();
            p.strokeColor = UiArt.A(_courseColour, alpha);
            p.lineWidth = width;
            Dashes(p, s0, s1, on, off);
            p.Stroke();
        }

        private void Dashes(Painter2D p, float s0, float s1, float on, float off)
        {
            p.BeginPath();
            for (float s = s0; s < s1; s += on + off)
            {
                float e = Mathf.Min(s + on, s1);
                p.MoveTo(PointAt(s));
                int i = SampleAfter(s);
                for (; i <= CourseSamples && _cLen[i] < e; i++) p.LineTo(_cPts[i]);
                p.LineTo(PointAt(e));
            }
        }

        /// <summary>The first sample further along than <paramref name="s"/>.</summary>
        private int SampleAfter(float s)
        {
            int lo = 0, hi = CourseSamples;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (_cLen[mid] <= s) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        /// <summary>The course's point <paramref name="s"/> along it (panel units).</summary>
        private Vector2 PointAt(float s)
        {
            if (s <= 0f) return _cPts[0];
            int i = SampleAfter(s);
            if (i > CourseSamples) return _cPts[CourseSamples];
            float l0 = _cLen[i - 1], l1 = _cLen[i];
            float t = l1 > l0 ? (s - l0) / (l1 - l0) : 0f;
            return Vector2.LerpUnclamped(_cPts[i - 1], _cPts[i], t);
        }

        // ================================================================== queries (self-tests)

        /// <summary>The airship is tagged on the map (found, in view and faded in).</summary>
        internal bool ShipShown => _ship is { Clear: true } s && s.Vis.Value(Now) > 0.5f;
        internal Vector2 ShipAt => _ship?.At ?? default;
        internal int RecentCount => _recentCount;
        internal int RecentRow(int i) => _recentRow[i];
        internal Rect RecentRect(int i) => _recentItem[i]?.worldBound ?? default;
        /// <summary>The course is drawn (ship and place apart, faded in).</summary>
        internal bool CourseShown => _courseVis.Target > 0.5f && _cAlpha > 0.05f;
        /// <summary>The course is drawn to an edge arrow for the ship / for the place (that end out of sight).</summary>
        internal bool CourseShipAtEdge => CourseShown && _cEdgeShip;
        internal bool CoursePlaceAtEdge => CourseShown && _cEdgePlace;
        /// <summary>Some of the course's line is on screen (not only its edge arrows).</summary>
        internal bool CourseSpans => CourseShown && _cSpan;
        /// <summary>Hidden and fully faded out: safe to destroy.</summary>
        internal bool Gone => !Shown && _shown.Settled(Now);
    }
}
