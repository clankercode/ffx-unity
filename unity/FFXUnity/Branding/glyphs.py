"""Hand-built letterforms F, X, U for the FFXU icon (B450 art round 2).

Every letter is drawn here from first principles. Stems, hairlines and blade
serifs are placed by the numbers in this file, and each letter is a set of
overlapping filled pieces that render as one shape under a single fill. No
font is used and nothing is traced from any logo or typeface.

The style: a high-contrast classical capital. Thick stems, hairline arms and
the thin X diagonal, and serifs that are short wedges with a concave bracket
and a needle tip (a blade, not a slab).

Coordinates: x right, y down, 1024 viewBox. A glyph is placed by its stem or
box origin (x0, y0 = cap line) and its cap height C. Weights are fractions of C.
"""


def fmt(v):
    s = f"{v:.1f}"
    return s[:-2] if s.endswith(".0") else s


def P(x, y):
    return f"{fmt(x)},{fmt(y)}"


class Weights:
    def __init__(self, stem=0.25, hair=0.088, serif=0.15, bracket=0.085, sharp=0.78,
                 x_thick=1.08, x_thin=1.25, u_hair=1.2, flare=0.07):
        self.stem = stem        # thick stroke width
        self.hair = hair        # thin stroke width
        self.serif = serif      # how far a serif tip reaches past its stroke
        self.bracket = bracket  # how far up the stroke the bracket climbs
        self.sharp = sharp      # 0.5 = soft fillet, 0.9 = near-straight wedge (concave)
        self.x_thick = x_thick  # X thick diagonal, times stem (measured across x)
        self.x_thin = x_thin    # X hairline diagonal, times hair
        self.u_hair = u_hair    # U thin right stem, times hair
        self.flare = flare      # stems pinch by this share of their width at mid-height


def serif(base_y, lx, rx, Jl, Bl, Jr, Br, k):
    """A wedge serif with concave brackets and needle tips.

    base_y: cap or base line the serif sits on. lx, rx: the tip x positions.
    Jl/Jr: points on the left/right stroke edge where the bracket ends.
    Bl/Br: where that stroke edge meets base_y. k pulls the bracket curve
    toward the corner (higher = sharper, more blade-like).
    """
    c1r = (rx + k * (Br[0] - rx), base_y)
    c2r = (Jr[0] + k * (Br[0] - Jr[0]), Jr[1] + k * (Br[1] - Jr[1]))
    c2l = (Jl[0] + k * (Bl[0] - Jl[0]), Jl[1] + k * (Bl[1] - Jl[1]))
    c1l = (lx + k * (Bl[0] - lx), base_y)
    return (f"M{P(lx, base_y)} L{P(rx, base_y)} C{P(*c1r)} {P(*c2r)} {P(*Jr)} "
            f"L{P(*Jl)} C{P(*c2l)} {P(*c1l)} {P(lx, base_y)} Z")


def vserif(x_l, x_r, base_y, d, C, w, reach_l=None, reach_r=None):
    """Serif on a vertical stroke spanning x_l..x_r. d=+1 baseline, -1 cap line."""
    t = w.bracket * C
    rl = w.serif * C if reach_l is None else reach_l
    rr = w.serif * C if reach_r is None else reach_r
    jy = base_y - d * t
    return serif(base_y, x_l - rl, x_r + rr,
                 (x_l, jy), (x_l, base_y), (x_r, jy), (x_r, base_y), w.sharp)


def bowed(P1, P2, Q2, Q1, f):
    """Quad P1-P2 (one long side) and Q1-Q2 (the other), both bowed toward each other
    by f at mid-length, so a stem flares out toward its ends."""
    def side(a, b, toward):
        mx, my = (a[0] + b[0]) / 2, (a[1] + b[1]) / 2
        dx, dy = toward[0] - mx, toward[1] - my
        d = (dx * dx + dy * dy) ** 0.5 or 1.0
        h = f / 0.75
        ox, oy = dx / d * h, dy / d * h
        c1 = (a[0] + (b[0] - a[0]) / 3 + ox, a[1] + (b[1] - a[1]) / 3 + oy)
        c2 = (a[0] + 2 * (b[0] - a[0]) / 3 + ox, a[1] + 2 * (b[1] - a[1]) / 3 + oy)
        return c1, c2
    mq = ((Q1[0] + Q2[0]) / 2, (Q1[1] + Q2[1]) / 2)
    mp = ((P1[0] + P2[0]) / 2, (P1[1] + P2[1]) / 2)
    a1, a2 = side(P1, P2, mq)
    b1, b2 = side(Q2, Q1, mp)
    return (f"M{P(*P1)} C{P(*a1)} {P(*a2)} {P(*P2)} L{P(*Q2)} "
            f"C{P(*b1)} {P(*b2)} {P(*Q1)} Z")


def f_width(C, w, arm):
    """Left serif tip to the rightmost point of an F."""
    rs = w.serif * C
    return rs + max(arm * C + 0.05 * C, w.stem * C + rs)


def glyph_F(x0, y0, C, w, arm=0.72, mid=0.60, midy=0.49):
    """F: thick stem, hairline arms, a blade beak and a spindle mid-serif."""
    S, h = w.stem * C, w.hair * C
    yb = y0 + C
    out = []
    out.append(bowed((x0, y0), (x0, yb), (x0 + S, yb), (x0 + S, y0), w.flare * S))
    # top arm, a little heavier than a hairline so it holds at small sizes
    xr = x0 + arm * C
    ht = h * 1.1
    out.append(f"M{P(x0 + S - 2, y0)} L{P(xr, y0)} L{P(xr, y0 + ht)} L{P(x0 + S - 2, y0 + ht)} Z")
    # beak: a curved blade dropping from the arm end to a sharp point
    tipx, tipy = xr + 0.03 * C, y0 + 0.31 * C
    out.append(f"M{P(xr - 0.26 * C, y0 + ht)} "
               f"C{P(xr - 0.08 * C, y0 + ht)} {P(xr - 0.004 * C, y0 + ht + 0.07 * C)} {P(tipx, tipy)} "
               f"C{P(xr + 0.04 * C, y0 + 0.19 * C)} {P(xr + 0.05 * C, y0 + 0.08 * C)} {P(xr + 0.05 * C, y0)} "
               f"L{P(xr - 0.26 * C, y0)} Z")
    # mid arm with a spindle serif that points up and down
    ym = y0 + midy * C
    hm = h
    xm = x0 + mid * C
    xa = x0 + S * 0.5        # start inside the stem: its right edge pinches in at mid-height
    out.append(f"M{P(xa, ym - hm / 2)} L{P(xm, ym - hm / 2)} L{P(xm, ym + hm / 2)} "
               f"L{P(xa, ym + hm / 2)} Z")
    sp = 0.13 * C
    out.append(f"M{P(xm - 0.15 * C, ym - hm / 2)} "
               f"C{P(xm - 0.04 * C, ym - hm / 2)} {P(xm + 0.006 * C, ym - hm / 2 - 0.02 * C)} "
               f"{P(xm + 0.018 * C, ym - sp)} L{P(xm + 0.018 * C, ym + sp)} "
               f"C{P(xm + 0.006 * C, ym + hm / 2 + 0.02 * C)} {P(xm - 0.04 * C, ym + hm / 2)} "
               f"{P(xm - 0.15 * C, ym + hm / 2)} Z")
    # foot serif (both sides) and the cap serif (left side only; the arm is the right)
    out.append(vserif(x0, x0 + S, yb, +1, C, w))
    t = w.bracket * C
    out.append(serif(y0, x0 - w.serif * C, x0 + S,
                     (x0, y0 + t), (x0, y0), (x0 + S, y0 + t), (x0 + S, y0), w.sharp))
    return out


def _edge_x(p, q, y):
    (x1, y1), (x2, y2) = p, q
    return x1 + (x2 - x1) * (y - y1) / (y2 - y1)


def glyph_X(x0, y0, C, W, w):
    """X: thick falling diagonal, hairline rising diagonal, serifs at all four ends.

    The box x0..x0+W holds the outer serif tips.
    """
    S, h = w.stem * C * w.x_thick, w.hair * C * w.x_thin
    rs = w.serif * C
    inner = rs * 0.3
    yb = y0 + C
    a = rs                                   # stroke ends sit one serif in from the box
    out = []
    tl, br = x0 + a, x0 + W - a
    A1, A2 = (tl, y0), (br - S, yb)          # thick, left edge
    B1, B2 = (tl + S, y0), (br, yb)          # thick, right edge
    out.append(bowed(A1, A2, B2, B1, w.flare * S * 0.8))
    tr, bl = x0 + W - a, x0 + a
    C1, C2 = (tr - h, y0), (bl, yb)          # thin, left edge
    D1, D2 = (tr, y0), (bl + h, yb)          # thin, right edge
    out.append(f"M{P(*C1)} L{P(*D1)} L{P(*D2)} L{P(*C2)} Z")
    t = w.bracket * C

    def sf(base, d, e_l, e_r, reach_l, reach_r):
        jy = base - d * t
        jl = (_edge_x(*e_l, jy), jy)
        jr = (_edge_x(*e_r, jy), jy)
        bl_ = (_edge_x(*e_l, base), base)
        br_ = (_edge_x(*e_r, base), base)
        return serif(base, bl_[0] - reach_l, br_[0] + reach_r, jl, bl_, jr, br_, w.sharp)

    out.append(sf(y0, -1, (A1, A2), (B1, B2), rs, inner))      # thick, top
    out.append(sf(yb, +1, (A1, A2), (B1, B2), inner, rs))      # thick, foot
    out.append(sf(y0, -1, (C1, C2), (D1, D2), inner, rs))      # thin, top
    out.append(sf(yb, +1, (C1, C2), (D1, D2), rs, inner))      # thin, foot
    return out


def glyph_U(x0, y0, C, W, w, bowl=0.42, bottom=0.6):
    """Capital U: thick left stem, a bowl that thins into a hairline right stem.

    x0 is the left stem's left edge; W the stem-to-stem width (no serifs).
    """
    S, h = w.stem * C, w.hair * C * w.u_hair
    yb = y0 + C
    xr = x0 + W
    k = 0.5523
    ryL = bowl * C
    yc = yb - ryL
    cx = x0 + 0.5 * W
    rxL, rxR = cx - x0, xr - cx
    ryR = ryL * 1.08
    yj = yb - ryR
    tb = S * bottom
    ybi = yb - tb
    xil, xir = x0 + S, xr - h
    cxi = xil + 0.58 * (xir - xil)
    yci = yc + 0.03 * C
    ryiL, ryiR = ybi - yci, ybi - yj
    rxiL, rxiR = cxi - xil, xir - cxi
    out = []
    out.append(
        f"M{P(x0, y0)} L{P(x0, yc)} "
        f"C{P(x0, yc + k * ryL)} {P(cx - k * rxL, yb)} {P(cx, yb)} "
        f"C{P(cx + k * rxR, yb)} {P(xr, yj + k * ryR)} {P(xr, yj)} "
        f"L{P(xr, y0)} L{P(xir, y0)} L{P(xir, yj)} "
        f"C{P(xir, yj + k * ryiR)} {P(cxi + k * rxiR, ybi)} {P(cxi, ybi)} "
        f"C{P(cxi - k * rxiL, ybi)} {P(xil, yci + k * ryiL)} {P(xil, yci)} "
        f"L{P(xil, y0)} Z")
    rs = w.serif * C
    out.append(vserif(x0, x0 + S, y0, -1, C, w))
    out.append(vserif(xir, xr, y0, -1, C, w, reach_l=rs * 0.9, reach_r=rs * 0.8))
    return out


def lettermark(w, C=312, cx=512, cy=512, row_gap=70, ff_gap=56, xu_gap=24,
               f_arm=0.72, x_w=0.98, u_w=0.80, dy=0):
    """Place F F / X U as two centred rows. Returns (ff, x, u) path lists and boxes."""
    rs = w.serif * C
    fw = f_width(C, w, f_arm)
    row1 = 2 * fw + ff_gap
    xf1 = cx - row1 / 2 + rs
    xf2 = xf1 + fw + ff_gap
    top = cy - row_gap / 2 - C + dy
    ff = glyph_F(xf1, top, C, w, arm=f_arm) + glyph_F(xf2, top, C, w, arm=f_arm)
    XW = x_w * C
    UW = u_w * C
    u_l, u_r = rs, rs * 0.8
    row2 = XW + xu_gap + u_l + UW + u_r
    bx = cx - row2 / 2
    y2 = cy + row_gap / 2 + dy
    xg = glyph_X(bx, y2, C, XW, w)
    ux = bx + XW + xu_gap + u_l
    ug = glyph_U(ux, y2, C, UW, w)
    boxes = {
        "F1": (xf1 - rs, top, xf1 - rs + fw, top + C),
        "F2": (xf2 - rs, top, xf2 - rs + fw, top + C),
        "X": (bx, y2, bx + XW, y2 + C),
        "U": (ux - u_l, y2, ux + UW + u_r, y2 + C),
    }
    return ff, xg, ug, boxes
