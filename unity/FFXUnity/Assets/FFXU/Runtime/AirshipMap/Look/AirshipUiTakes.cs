// FFXU (lane B463b round 2, airship-map-design): the two takes on the airship screen, drawn in 1080p panel units over
// the game's own map. Glass (the default, the owner's pick): FFX menu glass, deep-blue gradient panels with light-silver
// borders, brass trim as the accent, glass plates on the marks. Readout (the minimal switch): type and hairlines
// straight on the map with only a soft shade behind them, bare names on the marks. Layout keeps to the open sea the
// game's own sidebar used (left) and the cloud bank (bottom right), so the islands stay clear.
#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal sealed partial class AirshipUiScreen
    {
        private Label? _help;

        private static readonly Color GlassTop = UiArt.Hex("#28509c"), GlassMid = UiArt.Hex("#152d6a"), GlassLow = UiArt.Hex("#091637");
        private static readonly Color Cream = UiArt.Hex("#fff3da");

        private string HelpFor(int chosen) =>
            chosen >= 0 && chosen < Rows.Length ? "Confirm again to fly there." : "Choose a destination.";

        // ================================================================== FFX glass with brass trim

        private void BuildGlass()
        {
            // --- title, help ---
            var over = UiArt.Text("AIRSHIP  ·  FAHRENHEIT", UiArt.Barlow, 14f, UiArt.A(UiArt.BrassLight, 0.92f), 4f);
            UiArt.At(over, 50f, 44f, 0f, 0f);
            _uiLayer.Add(over);
            var title = UiArt.Text("Destination", UiArt.Cinzel, 38f, UiArt.White, 1f);
            UiArt.Shadow(title, 8f, 0.8f, 2f);
            UiArt.At(title, 47f, 62f, 0f, 0f);
            _uiLayer.Add(title);
            var rule = UiArt.Box();
            UiArt.At(rule, 50f, 116f, 400f, 1f);
            UiArt.Sheet(rule, UiArt.Gradient(false, UiArt.A(UiArt.Brass, 0.95f), UiArt.A(UiArt.Brass, 0.5f), UiArt.A(UiArt.Brass, 0f)));
            _uiLayer.Add(rule);
            var ruleTip = UiArt.Box();
            UiArt.At(ruleTip, 50f, 116.5f, 0f, 0f);
            ruleTip.Add(DiamondShape(4f, UiArt.BrassLight, Color.clear, 0f));
            _uiLayer.Add(ruleTip);
            _help = UiArt.Text(HelpFor(-1), UiArt.Lato, 18f, UiArt.A(UiArt.Silver, 0.94f));
            UiArt.Shadow(_help, 6f, 0.85f);
            UiArt.At(_help, 50f, 130f, 0f, 0f);
            _uiLayer.Add(_help);

            // --- the list in a glass panel ---
            const float px = 48f, py = 178f, pw = 404f, rowH = 38f, pad = 16f;
            _viewLeft = px + pw + 18f;
            const int visible = 14;
            var panel = GlassPanel(px, py, pw, rowH * visible + 2f * pad, brass: true);
            _uiLayer.Add(panel);
            _rowDim = UiArt.A(UiArt.Silver, 0.80f);
            _rowLit = UiArt.White;
            _rowChosen = UiArt.BrassLight;
            var bar = UiArt.Box("cursor");
            UiArt.At(bar, 6f, 0f, pw - 12f, rowH);
            UiArt.Radius(bar, 4f);
            UiArt.Sheet(bar, UiArt.Gradient(false, UiArt.A(UiArt.Hex("#9cc0ff"), 0.42f), UiArt.A(UiArt.Hex("#7aa2f0"), 0.20f), UiArt.A(UiArt.Hex("#7aa2f0"), 0.02f)));
            var barTop = UiArt.Box();
            UiArt.At(barTop, 0f, 0f, pw - 12f, 1f);
            UiArt.Sheet(barTop, UiArt.Gradient(false, UiArt.A(UiArt.White, 0.55f), UiArt.A(UiArt.White, 0f)));
            bar.Add(barTop);
            var barLow = UiArt.Box();
            UiArt.At(barLow, 0f, rowH - 1f, pw - 12f, 1f);
            UiArt.Sheet(barLow, UiArt.Gradient(false, UiArt.A(UiArt.White, 0.30f), UiArt.A(UiArt.White, 0f)));
            bar.Add(barLow);
            var barTab = UiArt.Box();
            UiArt.At(barTab, 0f, 7f, 3f, rowH - 14f);
            UiArt.Sheet(barTab, UiArt.Gradient(true, UiArt.BrassLight, UiArt.Brass, UiArt.BrassDark));
            bar.Add(barTab);
            BuildList(panel, new Rect(0f, pad, pw, 0f), new Vector2(px, py), rowH, visible, bar, (i, row) =>
            {
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.paddingLeft = 24f;
                var name = UiArt.Text(Rows[i].Name, UiArt.LatoSemi, 20f, _rowDim, 0.2f);
                UiArt.Shadow(name, 4f, 0.6f);
                row.Add(name);
                VisualElement? mark = null;
                if (Rows[i].Mark >= 0)
                {
                    mark = UiArt.Box();
                    UiArt.At(mark, pw - 30f, rowH * 0.5f, 0f, 0f);
                    mark.Add(DiamondShape(3.5f, UiArt.BrassLight, UiArt.A(UiArt.Night, 0.6f), 1f));
                    row.Add(mark);
                }
                return (name, mark);
            });
            _upArrow = Chevron(true, UiArt.A(UiArt.Silver, 0.85f));
            UiArt.At(_upArrow, pw * 0.5f - 10f, 1f, 20f, 13f);
            panel.Add(_upArrow);
            _downArrow = Chevron(false, UiArt.A(UiArt.Silver, 0.85f));
            UiArt.At(_downArrow, pw * 0.5f - 10f, rowH * visible + 2f * pad - 14f, 20f, 13f);
            panel.Add(_downArrow);
            // the hand of FFX's menus, as a brass pointer beside the panel
            _cursorPointer = new UiPaint((p, r) =>
            {
                p.BeginPath();
                p.MoveTo(new Vector2(2f, 2f));
                p.LineTo(new Vector2(r.width - 2f, r.height * 0.5f));
                p.LineTo(new Vector2(2f, r.height - 2f));
                p.LineTo(new Vector2(6f, r.height * 0.5f));
                p.ClosePath();
                p.fillColor = UiArt.BrassLight;
                p.Fill();
                p.strokeColor = UiArt.A(UiArt.Ink, 0.85f);
                p.lineWidth = 1f;
                p.lineJoin = LineJoin.Miter;
                p.Stroke();
            });
            UiArt.At(_cursorPointer, -8f, -8f, 16f, 16f);
            _pointerX = px - 16f;
            _uiLayer.Add(_cursorPointer);

            var hints = Hints(UiArt.A(UiArt.Silver, 0.88f), UiArt.White, UiArt.A(UiArt.Silver, 0.5f), UiArt.A(UiArt.Night, 0.6f), UiArt.Lato, 16f,
                "↑ ↓", "Select", "Enter", "Choose", "Esc", "Back");
            UiArt.AtPoint(hints, 52f, py + rowH * visible + 2f * pad + 22f);
            _uiLayer.Add(hints);

            // --- the readout with its compass, bottom right ---
            const float rw = 486f, rh = 156f;
            var read = GlassPanel(0f, 0f, rw, rh, brass: true);
            AtRight(read, 48f, 46f, rw, rh);
            _uiLayer.Add(read);
            var dial = CompassGlass(124f);
            UiArt.At(dial, 16f, 16f, 124f, 124f);
            read.Add(dial);
            _readHeadIdle = UiArt.Text("DESTINATION", UiArt.Barlow, 14f, UiArt.A(UiArt.Silver, 0.78f), 3f);
            UiArt.At(_readHeadIdle, 160f, 18f, 0f, 0f);
            read.Add(_readHeadIdle);
            _readHeadChosen = UiArt.Text("COURSE SET", UiArt.Barlow, 14f, UiArt.BrassLight, 3f);
            UiArt.At(_readHeadChosen, 160f, 18f, 0f, 0f);
            read.Add(_readHeadChosen);
            _readLamp = UiArt.Box();
            UiArt.At(_readLamp, rw - 26f, 27f, 0f, 0f);
            var lampGlow = UiArt.Box();
            UiArt.At(lampGlow, -5f, -5f, 10f, 10f);
            lampGlow.Add(UiArt.Glow(UiArt.A(UiArt.Amber, 0.7f), 9f));
            _readLamp.Add(lampGlow);
            _readLamp.Add(DiamondShape(4.5f, UiArt.Amber, UiArt.A(UiArt.Ink, 0.7f), 1f));
            read.Add(_readLamp);
            _readBody = UiArt.Box();
            UiArt.At(_readBody, 158f, 36f, rw - 176f, 112f);
            read.Add(_readBody);
            _readName = UiArt.Text("", UiArt.Cinzel, 27f, UiArt.White, 0.6f);
            UiArt.Shadow(_readName, 6f, 0.7f, 2f);
            UiArt.At(_readName, 0f, 0f, 0f, 0f);
            ReadNameFits(27f, rw - 176f - 8f);
            _readBody.Add(_readName);
            _readSub = UiArt.Text("", UiArt.Barlow, 15f, UiArt.A(UiArt.Silver, 0.80f), 2f);
            UiArt.At(_readSub, 2f, 42f, 0f, 0f);
            _readBody.Add(_readSub);
            _readAlt = UiArt.Text("", UiArt.Barlow, 16f, UiArt.A(UiArt.BrassLight, 0.8f), 1.2f);
            UiArt.At(_readAlt, 2f, 64f, 0f, 0f);
            _readBody.Add(_readAlt);
            var brg = UiArt.Text("BEARING", UiArt.Barlow, 13f, UiArt.A(UiArt.Silver, 0.6f), 2.5f);
            UiArt.At(brg, 160f, 126f, 0f, 0f);
            read.Add(brg);
            _heading = UiArt.Text("000°", UiArt.BarlowBold, 17f, UiArt.White, 1f);
            UiArt.At(_heading, 236f, 123f, 0f, 0f);
            read.Add(_heading);

            // what the panels cover: the title, list and hints column, and the readout (brackets stand 4 px out)
            Cover(40f, 38f, 420f, py + rowH * visible + 2f * pad + 54f - 38f);
            CoverRight(44f, 42f, rw + 8f, rh + 8f);

            // --- the map ---
            BuildAllMarks(
                discoverableR: 7.0f, discoverableRingR: 11.5f,
                regularR: 5.0f, regularRingR: 9.5f,
                discoverableEdge: UiArt.A(UiArt.White, 0.95f),
                discoverableRing: UiArt.A(UiArt.BrassLight, 0.90f),
                regularFill: UiArt.A(UiArt.White, 0.95f),
                regularRing: UiArt.A(UiArt.Silver, 0.92f),
                fillChosen: UiArt.BrassLight,
                ringHot: UiArt.BrassLight,
                leaderWidth: 1.5f, leader: UiArt.A(UiArt.White, 0.88f), leaderUnder: UiArt.A(UiArt.Night, 0.55f),
                dress: DressGlass);
            BuildReticle(UiArt.BrassLight, 9f, 2f, UiArt.A(UiArt.Night, 0.6f));
            _retClosed = 15f;
            _retOpen = 12f;
        }

        private void DressGlass(Mark m, bool left)
        {
            var plate = m.Plate;
            plate.style.paddingLeft = 12f; plate.style.paddingRight = 12f;
            plate.style.paddingTop = 5f; plate.style.paddingBottom = 6f;
            var shadow = UiArt.Box();
            UiArt.Fill(shadow, 3f);
            shadow.style.translate = new Translate(0f, 3f);
            shadow.Add(UiArt.Glow(UiArt.A(UiArt.Night, 0.5f), 10f));
            plate.Add(shadow);
            // the brass glow sits behind the glass, so only its halo shows round the plate (over the face it
            // turned the blue glass a muddy brown)
            m.Glow = UiArt.Box();
            UiArt.Fill(m.Glow);
            m.Glow.Add(UiArt.Glow(UiArt.A(UiArt.BrassLight, 0.42f), 12f));
            m.Glow.style.opacity = 0f;
            plate.Add(m.Glow);
            var face = UiArt.Box();
            UiArt.Fill(face);
            UiArt.Radius(face, 4f);
            UiArt.Sheet(face, UiArt.Gradient(true, UiArt.A(GlassTop, 0.86f), UiArt.A(GlassLow, 0.92f)));
            UiArt.Border(face, 1f, UiArt.A(UiArt.Silver, 0.55f));
            face.style.borderTopColor = UiArt.A(UiArt.White, 0.75f);
            plate.Add(face);
            m.Lit = UiArt.Box();
            UiArt.Fill(m.Lit);
            UiArt.Radius(m.Lit, 4f);
            UiArt.Border(m.Lit, 1f, UiArt.A(UiArt.BrassLight, 0.95f));
            m.Lit.style.opacity = 0f;
            plate.Add(m.Lit);
            m.Chosen = UiArt.Box();
            UiArt.Fill(m.Chosen);
            UiArt.Radius(m.Chosen, 4f);
            UiArt.Border(m.Chosen, 1.5f, UiArt.Brass);
            var tab = UiArt.Box();
            tab.style.position = Position.Absolute;
            tab.style.top = 4f; tab.style.bottom = 4f; tab.style.width = 3f;
            // the brass tab sits on the leader's side; a label that changes sides moves it
            m.Sided = l =>
            {
                tab.style.left = l ? StyleKeyword.Auto : 3f;
                tab.style.right = l ? 3f : StyleKeyword.Auto;
            };
            m.Sided(left);
            UiArt.Sheet(tab, UiArt.Gradient(true, UiArt.BrassLight, UiArt.Brass, UiArt.BrassDark));
            m.Chosen.Add(tab);
            m.Chosen.style.opacity = 0f;
            plate.Add(m.Chosen);
            m.Name = UiArt.Text(m.Place.Name, UiArt.LatoSemi, 18f, UiArt.White, 0.3f);
            UiArt.Shadow(m.Name, 4f, 0.7f);
            plate.Add(m.Name);
            m.Text = UiArt.A(UiArt.Silver, 0.95f);
            m.TextLit = UiArt.White;
            m.TextChosen = UiArt.BrassLight;
            m.LeaderIdle = 0.75f;
        }

        /// <summary>A glass panel: the FFX menu's deep-blue gradient, a light-silver hairline border with a brighter top
        /// edge, a soft sheen and a shadow, brass corner brackets as the trim. Content goes in the returned holder.</summary>
        private static VisualElement GlassPanel(float x, float y, float w, float h, bool brass)
        {
            var holder = UiArt.Box();
            UiArt.At(holder, x, y, w, h);
            var shadow = UiArt.Box();
            UiArt.Fill(shadow, 8f);
            shadow.style.translate = new Translate(0f, 8f);
            shadow.Add(UiArt.Glow(UiArt.A(UiArt.Night, 0.55f), 26f));
            holder.Add(shadow);
            var face = UiArt.Box();
            UiArt.Fill(face);
            UiArt.Radius(face, 7f);
            UiArt.Sheet(face, UiArt.Gradient(true, UiArt.A(GlassTop, 0.84f), UiArt.A(GlassMid, 0.87f), UiArt.A(GlassLow, 0.92f)));
            UiArt.Border(face, 1f, UiArt.A(UiArt.Silver, 0.52f));
            face.style.borderTopColor = UiArt.A(UiArt.White, 0.80f);
            holder.Add(face);
            var sheen = UiArt.Box();
            sheen.style.position = Position.Absolute;
            sheen.style.left = 1f; sheen.style.right = 1f; sheen.style.top = 1f;
            sheen.style.height = Length.Percent(40);
            UiArt.Radius(sheen, 6f, 6f, 0f, 0f);
            UiArt.Sheet(sheen, UiArt.Gradient(true, UiArt.A(UiArt.White, 0.11f), UiArt.A(UiArt.White, 0f)));
            holder.Add(sheen);
            if (brass) Brackets(holder, 15f, 2f, UiArt.Brass, 4f);
            return holder;
        }

        /// <summary>Four L-shaped corner pieces around <paramref name="box"/>, <paramref name="outset"/> outside it.</summary>
        private static void Brackets(VisualElement box, float arm, float width, Color colour, float outset)
        {
            for (int i = 0; i < 4; i++)
            {
                bool right = i == 1 || i == 2, bottom = i >= 2;
                var l = new UiPaint((p, r) =>
                {
                    p.strokeColor = colour;
                    p.lineWidth = width;
                    p.lineJoin = LineJoin.Miter;
                    p.lineCap = LineCap.Butt;
                    float h = width * 0.5f;
                    float x0 = right ? r.width - h : h, y0 = bottom ? r.height - h : h;
                    float x1 = right ? 0f : r.width, y1 = bottom ? 0f : r.height;
                    p.BeginPath();
                    p.MoveTo(new Vector2(x1, y0));
                    p.LineTo(new Vector2(x0, y0));
                    p.LineTo(new Vector2(x0, y1));
                    p.Stroke();
                });
                l.style.position = Position.Absolute;
                l.style.width = arm;
                l.style.height = arm;
                if (right) l.style.right = -outset; else l.style.left = -outset;
                if (bottom) l.style.bottom = -outset; else l.style.top = -outset;
                box.Add(l);
            }
        }

        private VisualElement CompassGlass(float size)
        {
            float r = size * 0.5f;
            var holder = UiArt.Box("compass");
            var face = UiArt.Box();
            UiArt.Fill(face);
            UiArt.Radius(face, r);
            UiArt.Sheet(face, UiArt.Gradient(true, UiArt.Hex("#1d4290"), UiArt.Hex("#0b1a44"), UiArt.Hex("#060f2a")));
            UiArt.Border(face, 1.5f, UiArt.A(UiArt.Silver, 0.7f));
            holder.Add(face);
            var c = new Vector2(r, r);
            holder.Add(Painted(size, p =>
            {
                Ring(p, c, r - 12f, UiArt.A(UiArt.Silver, 0.22f), 1f);
                PaintTicks(p, c, r - 3f, 4f, 8f, UiArt.A(UiArt.Silver, 0.5f), UiArt.A(UiArt.Silver, 0.9f), UiArt.BrassLight, 1.2f);
            }));
            Cardinals(holder, c, r - 22f, UiArt.BarlowBold, 13f, UiArt.A(UiArt.Silver, 0.85f), UiArt.BrassLight);
            _needle = Painted(size, p =>
            {
                float len = r - 18f, half = 5f;
                p.BeginPath();
                p.MoveTo(c + new Vector2(0f, -len)); p.LineTo(c + new Vector2(half, 0f)); p.LineTo(c + new Vector2(-half, 0f)); p.ClosePath();
                p.fillColor = UiArt.BrassLight; p.Fill();
                p.BeginPath();
                p.MoveTo(c + new Vector2(0f, -len)); p.LineTo(c + new Vector2(0f, 0f)); p.LineTo(c + new Vector2(-half, 0f)); p.ClosePath();
                p.fillColor = UiArt.Brass; p.Fill();
                p.BeginPath();
                p.MoveTo(c + new Vector2(0f, len * 0.62f)); p.LineTo(c + new Vector2(half * 0.8f, 0f)); p.LineTo(c + new Vector2(-half * 0.8f, 0f)); p.ClosePath();
                p.fillColor = UiArt.A(UiArt.Silver, 0.55f); p.Fill();
                Disc(p, c, 4.5f, UiArt.BrassLight);
                Ring(p, c, 4.5f, UiArt.A(UiArt.Ink, 0.8f), 1f);
            });
            holder.Add(_needle);
            return holder;
        }

        /// <summary>The readout name's own size and the width it may take; it shrinks from its left end, on the line
        /// under it, so the gap to that line stays.</summary>
        private void ReadNameFits(float size, float room)
        {
            _readNameSize = size;
            _readNameRoom = room;
            if (_readName != null) _readName.style.transformOrigin = new TransformOrigin(Length.Percent(0), Length.Percent(85));
        }

        /// <summary>Absolute, held to the panel's right and bottom edges (so it follows a wider or narrower screen).</summary>
        private static void AtRight(VisualElement e, float right, float bottom, float width, float height)
        {
            e.style.position = Position.Absolute;
            e.style.left = StyleKeyword.Auto; e.style.top = StyleKeyword.Auto;
            e.style.right = right; e.style.bottom = bottom; e.style.width = width; e.style.height = height;
        }

        /// <summary>A square painted layer of <paramref name="size"/> that turns about its centre.</summary>
        private static UiPaint Painted(float size, System.Action<Painter2D> paint)
        {
            var e = new UiPaint((p, r) => paint(p));
            UiArt.At(e, 0f, 0f, size, size);
            e.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50));
            return e;
        }

        // ================================================================== the minimal readout

        private void BuildReadout()
        {
            var shade = UiArt.Box();
            UiArt.At(shade, 0f, 0f, 700f, 1080f);
            UiArt.Sheet(shade, UiArt.Gradient(false, UiArt.A(UiArt.Night, 0.78f), UiArt.A(UiArt.Night, 0.55f), UiArt.A(UiArt.Night, 0.16f), UiArt.A(UiArt.Night, 0f)));
            _uiLayer.Add(shade);

            var over = UiArt.Text("DESTINATION", UiArt.Barlow, 14f, UiArt.A(UiArt.White, 0.78f), 6f);
            UiArt.At(over, 64f, 58f, 0f, 0f);
            _uiLayer.Add(over);
            var rule = UiArt.Box();
            UiArt.At(rule, 64f, 84f, 44f, 1f);
            rule.style.backgroundColor = UiArt.A(UiArt.White, 0.6f);
            _uiLayer.Add(rule);
            _help = UiArt.Text(HelpFor(-1), UiArt.Lato, 18f, UiArt.A(UiArt.White, 0.92f));
            UiArt.Shadow(_help, 6f, 0.8f);
            UiArt.At(_help, 64f, 98f, 0f, 0f);
            _uiLayer.Add(_help);

            const float lx = 40f, ly = 160f, lw = 420f, rowH = 36f;
            _viewLeft = lx + lw + 30f;
            const int visible = 16;
            _rowDim = UiArt.A(UiArt.White, 0.58f);
            _rowLit = UiArt.White;
            _rowChosen = UiArt.Amber;
            _rowShift = 12f;
            var bar = UiArt.Box("cursor");
            UiArt.At(bar, 0f, 0f, lw, rowH);
            UiArt.Sheet(bar, UiArt.Gradient(false, UiArt.A(UiArt.White, 0.13f), UiArt.A(UiArt.White, 0.05f), UiArt.A(UiArt.White, 0f)));
            var tick = UiArt.Box();
            UiArt.At(tick, 0f, 9f, 1.5f, rowH - 18f);
            tick.style.backgroundColor = UiArt.White;
            bar.Add(tick);
            BuildList(_uiLayer, new Rect(lx, ly, lw, 0f), Vector2.zero, rowH, visible, bar, (i, row) =>
            {
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.paddingLeft = 24f;
                var name = UiArt.Text(Rows[i].Name, UiArt.Lato, 20f, _rowDim, 0.3f);
                UiArt.Shadow(name, 6f, 0.8f);
                row.Add(name);
                VisualElement? mark = null;
                if (Rows[i].Mark >= 0)
                {
                    mark = UiArt.Box();
                    mark.style.width = 0f; mark.style.height = 0f;
                    mark.style.marginLeft = 14f;
                    mark.Add(DiamondShape(3f, UiArt.Amber, Color.clear, 0f));
                    row.Add(mark);
                }
                return (name, mark);
            });
            _upArrow = Chevron(true, UiArt.A(UiArt.White, 0.8f), 12f, 5f, 1.3f);
            UiArt.At(_upArrow, lx + 20f, ly - 18f, 18f, 11f);
            _uiLayer.Add(_upArrow);
            _downArrow = Chevron(false, UiArt.A(UiArt.White, 0.8f), 12f, 5f, 1.3f);
            UiArt.At(_downArrow, lx + 20f, ly + rowH * visible + 6f, 18f, 11f);
            _uiLayer.Add(_downArrow);

            var hints = Hints(UiArt.A(UiArt.White, 0.72f), UiArt.White, UiArt.A(UiArt.White, 0.35f), UiArt.A(UiArt.Night, 0.25f),
                UiArt.Lato, 15f, "↑ ↓", "Select", "Enter", "Choose", "Esc", "Back");
            UiArt.AtPoint(hints, 64f, 1080f - 66f);
            _uiLayer.Add(hints);

            // --- readout, bottom right, on a soft shade ---
            var corner = UiArt.Box("readout");
            AtRight(corner, 0f, 0f, 474f, 186f);
            _uiLayer.Add(corner);
            const float bx = 0f, by = 0f;
            // a wide soft oval under the text, spilling off the screen's edges, so there is no edge to see
            var blob = UiArt.Box();
            UiArt.At(blob, bx - 170f, by - 110f, 860f, 420f);
            UiArt.Sheet(blob, UiArt.Shade());
            blob.style.unityBackgroundImageTintColor = UiArt.A(UiArt.Night, 0.72f);
            corner.Add(blob);
            var dial = CompassThin(92f);
            UiArt.At(dial, bx, by + 22f, 92f, 92f);
            corner.Add(dial);
            _heading = UiArt.Text("000°", UiArt.BarlowBold, 15f, UiArt.White, 1.5f);
            _heading.style.position = Position.Absolute;
            _heading.style.left = bx + 46f;
            _heading.style.top = by + 124f;
            _heading.style.translate = new Translate(Length.Percent(-50), 0f);
            UiArt.Shadow(_heading, 6f, 0.8f);
            corner.Add(_heading);
            float tx = bx + 120f;
            _readHeadIdle = UiArt.Text("COURSE", UiArt.Barlow, 13f, UiArt.A(UiArt.White, 0.72f), 5f);
            UiArt.At(_readHeadIdle, tx, by + 20f, 0f, 0f);
            corner.Add(_readHeadIdle);
            _readHeadChosen = UiArt.Text("COURSE SET", UiArt.Barlow, 13f, UiArt.Amber, 5f);
            UiArt.At(_readHeadChosen, tx, by + 20f, 0f, 0f);
            corner.Add(_readHeadChosen);
            _readBody = UiArt.Box();
            UiArt.At(_readBody, tx, by + 40f, 340f, 120f);
            corner.Add(_readBody);
            _readName = UiArt.Text("", UiArt.Cinzel, 30f, UiArt.White, 0.8f);
            UiArt.Shadow(_readName, 8f, 0.85f, 2f);
            UiArt.At(_readName, -1f, 0f, 0f, 0f);
            ReadNameFits(30f, 340f);
            _readBody.Add(_readName);
            var nameRule = UiArt.Box();
            UiArt.At(nameRule, 0f, 48f, 220f, 1f);
            UiArt.Sheet(nameRule, UiArt.Gradient(false, UiArt.A(UiArt.White, 0.7f), UiArt.A(UiArt.White, 0f)));
            _readBody.Add(nameRule);
            _readSub = UiArt.Text("", UiArt.Barlow, 14f, UiArt.A(UiArt.White, 0.74f), 2.5f);
            UiArt.Shadow(_readSub, 5f, 0.8f);
            UiArt.At(_readSub, 0f, 58f, 0f, 0f);
            _readBody.Add(_readSub);
            _readAlt = UiArt.Text("", UiArt.Barlow, 15f, UiArt.A(UiArt.Amber, 0.78f), 1.2f);
            UiArt.Shadow(_readAlt, 5f, 0.8f);
            UiArt.At(_readAlt, 0f, 80f, 0f, 0f);
            _readBody.Add(_readAlt);

            // what the type covers: the title, help and list column, the hints, the readout corner
            Cover(36f, 50f, lw + 12f, ly + rowH * visible + 24f - 50f);
            Cover(56f, 1080f - 76f, 420f, 48f);
            CoverRight(0f, 0f, 474f, 186f);

            // --- the map ---
            BuildAllMarks(
                discoverableR: 6.5f, discoverableRingR: 10.5f,
                regularR: 4.5f, regularRingR: 8.5f,
                discoverableEdge: UiArt.White,
                discoverableRing: UiArt.A(UiArt.Amber, 0.88f),
                regularFill: UiArt.A(UiArt.White, 0.95f),
                regularRing: UiArt.A(UiArt.White, 0.88f),
                fillChosen: UiArt.Amber,
                ringHot: UiArt.Amber,
                leaderWidth: 1.2f, leader: UiArt.A(UiArt.White, 0.85f), leaderUnder: UiArt.A(UiArt.Night, 0.55f),
                dress: DressReadout);
            BuildReticle(UiArt.White, 8f, 1.5f, UiArt.A(UiArt.Night, 0.55f));
            _retClosed = 14f;
            _retOpen = 10f;
        }

        private void DressReadout(Mark m, bool left)
        {
            var plate = m.Plate;
            plate.style.paddingLeft = 6f; plate.style.paddingRight = 6f;
            plate.style.paddingTop = 2f; plate.style.paddingBottom = 6f;
            m.Glow = UiArt.Box();
            UiArt.Fill(m.Glow, 4f);
            m.Glow.Add(UiArt.Glow(UiArt.A(UiArt.Night, 0.5f), 14f));
            m.Glow.style.opacity = 0f;
            plate.Add(m.Glow);
            m.Lit = UiArt.Box();
            m.Lit.style.position = Position.Absolute;
            m.Lit.style.left = 6f; m.Lit.style.right = 6f; m.Lit.style.bottom = 1f; m.Lit.style.height = 1f;
            m.Lit.style.backgroundColor = UiArt.White;
            m.Lit.style.opacity = 0f;
            plate.Add(m.Lit);
            m.Chosen = UiArt.Box();
            m.Chosen.style.position = Position.Absolute;
            m.Chosen.style.left = 6f; m.Chosen.style.right = 6f; m.Chosen.style.bottom = 0f; m.Chosen.style.height = 2f;
            m.Chosen.style.backgroundColor = UiArt.Amber;
            m.Chosen.style.opacity = 0f;
            plate.Add(m.Chosen);
            m.Name = UiArt.Text(m.Place.Name, UiArt.LatoSemi, 18f, UiArt.White, 0.4f);
            UiArt.Shadow(m.Name, 6f, 0.95f);
            plate.Add(m.Name);
            m.Text = UiArt.A(UiArt.White, 0.9f);
            m.TextLit = UiArt.White;
            m.TextChosen = UiArt.Amber;
            m.LeaderIdle = 0.65f;
        }

        private VisualElement CompassThin(float size)
        {
            float r = size * 0.5f;
            var holder = UiArt.Box("compass");
            var c = new Vector2(r, r);
            holder.Add(Painted(size, p =>
            {
                Disc(p, c, r - 1f, UiArt.A(UiArt.Night, 0.35f));
                Ring(p, c, r - 1f, UiArt.A(UiArt.White, 0.6f), 1f);
                PaintTicks(p, c, r - 4f, 3f, 7f, UiArt.A(UiArt.White, 0.4f), UiArt.A(UiArt.White, 0.85f), UiArt.Amber, 1f);
            }));
            _needle = Painted(size, p =>
            {
                p.strokeColor = UiArt.White;
                p.lineWidth = 1.5f;
                p.lineCap = LineCap.Round;
                p.BeginPath(); p.MoveTo(c + new Vector2(0f, r * 0.45f)); p.LineTo(c + new Vector2(0f, -(r - 14f))); p.Stroke();
                p.BeginPath();
                p.MoveTo(c + new Vector2(0f, -(r - 10f))); p.LineTo(c + new Vector2(4f, -(r - 19f))); p.LineTo(c + new Vector2(-4f, -(r - 19f))); p.ClosePath();
                p.fillColor = UiArt.Amber; p.Fill();
                Disc(p, c, 2.5f, UiArt.White);
            });
            holder.Add(_needle);
            return holder;
        }
    }
}
