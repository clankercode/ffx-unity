"""FFXU icon art, round 4 (B450): the frame and the wordmark as plain SVG (no text, fonts, links or rasters).

The letters are FFXU's own serif from round 2 (glyphs.py: blade serifs, hairline arms, a curved beak and a spindle
mid-serif on F), set narrower and taller for a one-row wordmark. They are not the Final Fantasy logo lettering. The
separators (slash, colon, bar) and the rule are drawn here too: the rule is short, centred and pointed at both ends,
with a lozenge in the middle, not a bar spanning the word. There is no trademark sign.
"""
from glyphs import P, Weights, f_width, fmt, glyph_F, glyph_U, glyph_X

# ------------------------------------------------------------------ frame
OUT, RAD = 24, 196          # the tile's outer edge and corner radius
RIM = 16                    # gold outer rim
BAND = 40                   # teal band, inside the rim
PIC = OUT + RIM + BAND      # the picture's edge (80)
PIC_RAD = RAD - RIM - BAND

GOLD_STOPS = [(0, "#fbe9a6"), (0.22, "#d9ad52"), (0.45, "#f6dc8c"), (0.62, "#a77a2c"), (0.82, "#e7c46e"),
              (1, "#8c6422")]


def rr(off, rad):
    """A rounded rect inset by off on every side of the 1024 box."""
    w = 1024 - 2 * off
    return f'x="{fmt(off)}" y="{fmt(off)}" width="{fmt(w)}" height="{fmt(w)}" rx="{fmt(rad)}"'


def rr_point(off, rad, s):
    """A point and outward normal at arc-length fraction s round a rounded rect (clockwise from top centre)."""
    import math
    a, b = off, 1024 - off
    straight = (b - a) - 2 * rad
    arc = math.pi * rad / 2
    per = 4 * (straight + arc)
    d = (s % 1.0) * per
    segs = [("line", (512, a), (1, 0), straight / 2), ("arc", (b - rad, a + rad), -math.pi / 2, arc),
            ("line", (b, a + rad), (0, 1), straight), ("arc", (b - rad, b - rad), 0.0, arc),
            ("line", (b - rad, b), (-1, 0), straight), ("arc", (a + rad, b - rad), math.pi / 2, arc),
            ("line", (a, b - rad), (0, -1), straight), ("arc", (a + rad, a + rad), math.pi, arc),
            ("line", (a + rad, a), (1, 0), straight / 2)]
    for i, (kind, p, q, L) in enumerate(segs):
        if d <= L or i == len(segs) - 1:
            d = min(d, L)
            if kind == "line":
                (x, y), (dx, dy) = p, q
                return (x + dx * d, y + dy * d), (dy, -dx)
            ang = q + d / rad
            c = p
            return (c[0] + rad * math.cos(ang), c[1] + rad * math.sin(ang)), (math.cos(ang), math.sin(ang))
        d -= L
    return (512, a), (0, -1)


def filigree():
    """Two interlaced gold waves along the band and a gold lozenge at each corner and side: a fine cord, ours."""
    import math
    mid = OUT + RIM + BAND / 2
    rad = RAD - RIM - BAND / 2
    n = 2400
    paths = []
    for phase in (0.0, math.pi):
        pts = []
        for i in range(n + 1):
            s = i / n
            (x, y), (nx, ny) = rr_point(mid, rad, s)
            o = 9.0 * math.sin(2 * math.pi * 32 * s + phase)
            pts.append((x + nx * o, y + ny * o))
        paths.append("M" + " L".join(P(*p) for p in pts) + " Z")
    jewels = []
    for k in range(8):
        (x, y), (nx, ny) = rr_point(mid, rad, k / 8)
        tx, ty = -ny, nx
        L, T = (15, 7.5) if k % 2 else (11, 5.5)
        jewels.append(f"M{P(x + tx * L, y + ty * L)} L{P(x + nx * T, y + ny * T)} "
                      f"L{P(x - tx * L, y - ty * L)} L{P(x - nx * T, y - ny * T)} Z")
    return paths, jewels


FRAMES = {
    # round 5/6's frame: gold rim, teal band with a gold cord and eight lozenges, gold line round the picture
    "teal": dict(rim=16, band=40, fill="url(#teal)", cord=True, jewels=8),
    # the band takes the night sky's own blue, so the tile reads as one piece; a fine gold double line and four
    # corner lozenges instead of the cord
    "night": dict(rim=10, band=32, fill="url(#nightband)", cord=False, jewels=4),
    # the band carries the pyreflies' colours (cyan, violet, pink, gold) dimmed, between two fine gold lines
    "aurora": dict(rim=9, band=26, fill="url(#aurora)", cord=False, jewels=0),
    # no band: the picture runs out to a slim gold rim, so the scene is larger
    "slim": dict(rim=14, band=0, fill=None, cord=False, jewels=0),
}


def pic_geom(style):
    f = FRAMES[style]
    pic = OUT + f["rim"] + f["band"]
    return pic, RAD - f["rim"] - f["band"]


def frame_defs():
    stops = "".join(f'<stop offset="{o}" stop-color="{c}"/>' for o, c in GOLD_STOPS)
    return f"""
<linearGradient id="gold" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="1024" y2="1024">{stops}</linearGradient>
<linearGradient id="teal" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#23807f"/><stop offset="0.5" stop-color="#155f66"/><stop offset="1" stop-color="#0d4650"/>
</linearGradient>
<linearGradient id="nightband" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#0a1532"/><stop offset="0.55" stop-color="#0f2447"/><stop offset="1" stop-color="#0b2a3a"/>
</linearGradient>
<linearGradient id="aurora" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="1024" y2="1024">
  <stop offset="0" stop-color="#1b6f86"/><stop offset="0.28" stop-color="#3a3f8f"/><stop offset="0.5" stop-color="#7a3a7c"/>
  <stop offset="0.72" stop-color="#3a3f8f"/><stop offset="0.88" stop-color="#7a5a2a"/><stop offset="1" stop-color="#1b6f86"/>
</linearGradient>
<radialGradient id="bandshade" cx="0.5" cy="0.45" r="0.62">
  <stop offset="0.8" stop-color="#000" stop-opacity="0"/><stop offset="1" stop-color="#000" stop-opacity="0.28"/>
</radialGradient>
<filter id="soft" x="-5%" y="-5%" width="110%" height="110%"><feGaussianBlur stdDeviation="2.2"/></filter>
<filter id="inset" x="-5%" y="-5%" width="110%" height="110%"><feGaussianBlur stdDeviation="7"/></filter>
"""


def jewels_at(mid, rad, count):
    """count gold lozenges round the band: 8 = corners and sides (round 5), 4 = corners only."""
    out = []
    for k in range(count):
        frac = k / count + (0.125 if count == 4 else 0.0)
        (x, y), (nx, ny) = rr_point(mid, rad, frac)
        tx, ty = -ny, nx
        L, T = (15, 7.5) if (count == 4 or k % 2) else (11, 5.5)
        out.append(f"M{P(x + tx * L, y + ty * L)} L{P(x + nx * T, y + ny * T)} "
                   f"L{P(x - tx * L, y - ty * L)} L{P(x - nx * T, y - ny * T)} Z")
    return out


def frame(simple=False, style="teal"):
    f = FRAMES[style]
    rim, band = f["rim"], f["band"]
    pic, pic_rad = pic_geom(style)
    waves, _ = filigree() if f["cord"] and not simple else ([], [])
    band_mid = OUT + rim + band / 2
    band_rad = RAD - rim - band / 2
    jewels = [] if simple else jewels_at(band_mid, band_rad, f["jewels"]) if band else []
    out = [
        f'<rect {rr(pic - 2, pic_rad + 2)} fill="none" stroke="#020a14" stroke-width="14" opacity="0.55" '
        f'filter="url(#inset)"/>',
    ]
    if band:
        out += [
            f'<rect {rr(band_mid, band_rad)} fill="none" stroke="{f["fill"]}" stroke-width="{band + 1}"/>',
            f'<rect {rr(band_mid, band_rad)} fill="none" stroke="#04222a" stroke-width="{band + 1}" opacity="0.25"/>',
        ]
        if not f["cord"] and not simple:
            # a fine gold double line along the middle of the band
            for d in (-band * 0.22, band * 0.22):
                out.append(f'<rect {rr(band_mid + d, band_rad - d)} fill="none" stroke="#e9c873" '
                           f'stroke-width="1.3" opacity="0.7"/>')
    out += [
        '<g fill="none" stroke="#e9c873" stroke-width="2" stroke-linecap="round" opacity="0.62">'
        + "".join(f'<path d="{d}"/>' for d in waves) + "</g>",
        '<g fill="url(#gold)" stroke="#3b2808" stroke-width="1.2">'
        + "".join(f'<path d="{d}"/>' for d in jewels) + "</g>",
        f'<rect {rr(pic + 1.5, pic_rad - 1.5)} fill="none" stroke="#01060c" stroke-width="3" opacity="0.6" '
        f'filter="url(#soft)"/>',
        f'<rect {rr(pic - 1.5, pic_rad + 1.5)} fill="none" stroke="url(#gold)" stroke-width="{4 if band else 3}"/>',
        f'<rect {rr(OUT + rim / 2, RAD - rim / 2)} fill="none" stroke="url(#gold)" stroke-width="{rim}"/>',
        f'<rect {rr(OUT + rim, RAD - rim)} fill="none" stroke="#3b2808" stroke-width="1.6" opacity="0.7"/>',
        f'<rect {rr(OUT + 0.8, RAD - 0.8)} fill="none" stroke="#4a330c" stroke-width="1.6" opacity="0.8"/>',
        f'<rect {rr(OUT + 4.5, RAD - 4.5)} fill="none" stroke="#fff6cf" stroke-width="1.4" opacity="0.55"/>',
    ]
    return "\n".join(out)


# ------------------------------------------------------------------ wordmark
W = Weights(stem=0.18, hair=0.058, serif=0.075, bracket=0.065, sharp=0.8, x_thick=1.1, x_thin=1.3,
            u_hair=1.3, flare=0.07)
F_ARM, F_MID = 0.46, 0.40
X_W, U_W = 0.66, 0.50
GAP = 0.06                  # space between letter boxes, times C
BASE = 596                  # baseline
MAX_W, MAX_C = 650, 270


def lozenge(cx, cy, rx, ry):
    return f"M{P(cx - rx, cy)} L{P(cx, cy - ry)} L{P(cx + rx, cy)} L{P(cx, cy + ry)} Z"


def sep_slash(x0, y0, C, w=None):
    """A slash: a tapered stroke, heavier in the middle, from below the baseline to above the cap line."""
    w_ = w or W
    over = 0.05 * C
    w = 0.30 * C
    t = w_.hair * C * 1.9
    bx, by = x0, y0 + C
    tx, ty = x0 + w, y0 - over
    mx, my = (bx + tx) / 2, (by + ty) / 2
    import math
    L = math.hypot(tx - bx, ty - by)
    nx, ny = (ty - by) / L, -(tx - bx) / L
    pts = [(bx, by), (mx + nx * t / 2, my + ny * t / 2), (tx, ty), (mx - nx * t / 2, my - ny * t / 2)]
    d = (f"M{P(*pts[0])} Q{P(bx + (mx - bx) * 0.5 + nx * t * 0.55, by + (my - by) * 0.5 + ny * t * 0.55)} "
         f"{P(*pts[1])} Q{P(tx + (mx - tx) * 0.5 + nx * t * 0.55, ty + (my - ty) * 0.5 + ny * t * 0.55)} "
         f"{P(*pts[2])} Q{P(tx + (mx - tx) * 0.5 - nx * t * 0.55, ty + (my - ty) * 0.5 - ny * t * 0.55)} "
         f"{P(*pts[3])} Q{P(bx + (mx - bx) * 0.5 - nx * t * 0.55, by + (my - by) * 0.5 - ny * t * 0.55)} "
         f"{P(*pts[0])} Z")
    return [d], w


def sep_colon(x0, y0, C, w=None):
    """A colon of two lozenges, set on the letters' middle band."""
    r = 0.072 * C * ((w or W).stem / W.stem) ** 0.5
    cx = x0 + r
    return [lozenge(cx, y0 + 0.36 * C, r, r * 1.25), lozenge(cx, y0 + C - 0.13 * C, r, r * 1.25)], 2 * r


def sep_bar(x0, y0, C, w=None):
    """A bar: a slim stroke tapering to needle points past the cap line and the baseline, a lozenge at its waist."""
    over = 0.05 * C
    t = (w or W).hair * C * 1.7
    cx = x0 + t * 1.6
    top, bot = y0 - over, y0 + C + over
    mid = y0 + C / 2
    d = (f"M{P(cx, top)} C{P(cx + t * 0.5, top + 0.25 * C)} {P(cx + t * 0.5, mid - 0.2 * C)} {P(cx + t * 0.5, mid)} "
         f"C{P(cx + t * 0.5, mid + 0.2 * C)} {P(cx + t * 0.5, bot - 0.25 * C)} {P(cx, bot)} "
         f"C{P(cx - t * 0.5, bot - 0.25 * C)} {P(cx - t * 0.5, mid + 0.2 * C)} {P(cx - t * 0.5, mid)} "
         f"C{P(cx - t * 0.5, mid - 0.2 * C)} {P(cx - t * 0.5, top + 0.25 * C)} {P(cx, top)} Z")
    return [d, lozenge(cx, mid, t * 1.6, t * 2.6)], t * 3.2


SEPS = {"/": sep_slash, ":": sep_colon, "|": sep_bar}


def letter_width(ch, C, w=None):
    w = w or W
    rs = w.serif * C
    if ch == "F":
        return f_width(C, w, F_ARM)
    if ch == "X":
        return X_W * C
    if ch == "U":
        return rs + U_W * C + rs * 0.8
    return SEPS[ch](0, 0, C, w)[1]


def layout(word, C, w=None):
    """Place each glyph. Returns [(char, paths)], the ink box, and the rule's extent."""
    w = w or W
    widths = [letter_width(ch, C, w) for ch in word]
    gaps = [(GAP * 2.6 if (a in SEPS or b in SEPS) else GAP) * C for a, b in zip(word, word[1:])]
    total = sum(widths) + sum(gaps)
    x = 512 - total / 2
    y0 = BASE - C
    out = []
    rs = w.serif * C
    for i, ch in enumerate(word):
        if ch == "F":
            paths = glyph_F(x + rs, y0, C, w, arm=F_ARM, mid=F_MID)
        elif ch == "X":
            paths = glyph_X(x, y0, C, widths[i], w)
        elif ch == "U":
            paths = glyph_U(x + rs, y0, C, U_W * C, w)
        else:
            paths = SEPS[ch](x, y0, C, w)[0]
        out.append((ch, paths))
        x += widths[i] + (gaps[i] if i < len(gaps) else 0)
    return out, (512 - total / 2, y0, 512 + total / 2, BASE), total


def fit_c(word, w=None, max_w=MAX_W, max_c=MAX_C):
    C = max_c
    for _ in range(30):
        total = layout(word, C, w)[2]
        if total <= max_w:
            break
        C *= max_w / total
    return C


def rule(C, total):
    """A short centred rule under the word: pointed at both ends, a lozenge in the middle."""
    y = BASE + 0.15 * C
    # round 6b (owner 2026-12-16): "widen the bar underneath the letters": the rule now spans about 90% of the
    # letters' drawn width (they are squashed to SX), still pointed at both ends with a lozenge in the middle
    half = total * SX * 0.45
    t = 0.026 * C
    d = (f"M{P(512 - half, y)} Q{P(512 - half * 0.5, y - t)} {P(512 - 0.06 * C, y - t)} L{P(512 + 0.06 * C, y - t)} "
         f"Q{P(512 + half * 0.5, y - t)} {P(512 + half, y)} Q{P(512 + half * 0.5, y + t)} {P(512 + 0.06 * C, y + t)} "
         f"L{P(512 - 0.06 * C, y + t)} Q{P(512 - half * 0.5, y + t)} {P(512 - half, y)} Z")
    return [d, lozenge(512, y, 0.07 * C, 0.05 * C)], y + 0.05 * C


def wordmark_defs():
    return """
<linearGradient id="ivory" gradientUnits="userSpaceOnUse" x1="0" y1="280" x2="0" y2="640">
  <stop offset="0" stop-color="#fffdf6"/><stop offset="0.5" stop-color="#f6efdc"/><stop offset="1" stop-color="#dccfae"/>
</linearGradient>
<linearGradient id="goldink" gradientUnits="userSpaceOnUse" x1="0" y1="280" x2="0" y2="640">
  <stop offset="0" stop-color="#ffe29a"/><stop offset="0.55" stop-color="#f2b13c"/><stop offset="1" stop-color="#c97a16"/>
</linearGradient>
<linearGradient id="sheen" gradientUnits="userSpaceOnUse" x1="0" y1="280" x2="0" y2="640">
  <stop offset="0" stop-color="#fff" stop-opacity="0.9"/><stop offset="0.45" stop-color="#fff" stop-opacity="0"/>
</linearGradient>
"""


# The small-size master (drawn at 1024, shown only at 48 px and below): heavier strokes, a bigger word, no rule.
W_SMALL = Weights(stem=0.235, hair=0.088, serif=0.07, bracket=0.06, sharp=0.75, x_thick=1.08, x_thin=1.25,
                  u_hair=1.25, flare=0.04)


# Round 5 (owner, 2026-12-16): the letters are squashed to 0.8 of their width and stretched to 1.2 of their height,
# about the centre of the letters; the rule under them moves down to stay clear.
SX, SY = 0.8, 1.2


def letter_transform(C):
    cy = BASE - C / 2
    return f"translate(512,{fmt(cy)}) scale({SX},{SY}) translate(-512,{fmt(-cy)})", cy


def wordmark(word, gold_u=False, outline=9.0, w=None, max_w=MAX_W, max_c=MAX_C, with_rule=True):
    C = fit_c(word, w, max_w, max_c)
    glyphs, box, total = layout(word, C, w)
    T, cy = letter_transform(C)
    rule_dy = (SY - 1) * C / 2
    if with_rule:
        rpaths, rule_bottom = rule(C, total)
        rule_bottom += rule_dy
    else:
        rpaths, rule_bottom = [], cy + SY * (BASE - cy) + 0.03 * C
    ivory = [d for ch, ps in glyphs for d in ps if not (gold_u and ch == "U")]
    gold = [d for ch, ps in glyphs for d in ps if gold_u and ch == "U"]

    def g(ds):
        return "".join(f'<path d="{d}"/>' for d in ds)

    def lt(ds):
        return f'<g transform="{T}">{g(ds)}</g>' if ds else ""

    def rl():
        return f'<g transform="translate(0,{fmt(rule_dy)})">{g(rpaths)}</g>' if rpaths else ""

    allp = lt(ivory + gold) + rl()
    out = [
        f'<g fill="#0a1626" stroke="#0a1626" stroke-width="{outline}" stroke-linejoin="round" opacity="0.92">'
        f'{allp}</g>',
        f'<g fill="url(#ivory)">{lt(ivory)}{rl()}</g>',
    ]
    if gold:
        out.append(f'<g fill="url(#goldink)">{lt(gold)}</g>')
    out.append(f'<g fill="url(#sheen)" opacity="0.35">{lt(ivory + gold)}</g>')
    # the ink box after the squash and stretch (kept for reference and the print line)
    x0 = 512 + SX * (box[0] - 512)
    x1 = 512 + SX * (box[2] - 512)
    y0 = cy + SY * (box[1] - cy)
    ink = (x0 - 0.08 * C, y0 - 0.1 * C, x1 + 0.08 * C, rule_bottom + 4)
    # the keep-out shape for the pyreflies: the letters themselves (and the rule), grown by a few pixels,
    # never their bounding box
    keep = (f'<g fill="#fff" stroke="#fff" stroke-width="{fmt(outline + 12)}" stroke-linejoin="round">'
            f'{allp}</g>')
    return "\n".join(out), ink, C, keep


def overlay_svg(word, gold_u=False, small=False, frame_style="teal"):
    """The frame and the wordmark over a transparent picture. small=True draws the small-size master."""
    if small:
        wm, ink, C, keep = wordmark(word, gold_u, outline=15.0, w=W_SMALL, max_w=790, max_c=340,
                                    with_rule=False)
        dy = 500 - (BASE - C / 2)          # centre the bigger word a little above the middle
        wm = f'<g transform="translate(0,{fmt(dy)})">{wm}</g>'
        keep = f'<g transform="translate(0,{fmt(dy)})">{keep}</g>'
        ink = (ink[0], ink[1] + dy, ink[2], ink[3] + dy)
    else:
        wm, ink, C, keep = wordmark(word, gold_u)
    svg = ('<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 1024 1024">\n'
           f'<defs>{frame_defs()}{wordmark_defs()}'
           f'<clipPath id="pic"><rect {rr(*pic_geom(frame_style))}/></clipPath></defs>\n'
           f'<g clip-path="url(#pic)">\n{wm}\n</g>\n{frame(simple=small, style=frame_style)}\n</svg>\n')
    keep_svg = ('<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 1024 1024">\n'
                f'{keep}\n</svg>\n')
    return svg, ink, C, keep_svg


def mask_svg():
    return ('<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 1024 1024">'
            f'<rect {rr(OUT, RAD)} fill="#fff"/></svg>\n')
