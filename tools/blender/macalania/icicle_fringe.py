"""FFXU lane B550: maca05's frozen overflow under the right-hand rock lip (Blender 5, headless).

    blender -b --factory-startup -P tools/blender/macalania/icicle_fringe.py -- --out DIR [--seed N] [--name NAME]
        [--preview PNG --eye " x,y,z" --target " x,y,z" --fov DEG]

(a leading space keeps a negative coordinate list from being read as a flag)

Writes DIR/maca05-lip-icicles.txt (FloraHeroes' text mesh). The piece's origin is ORIGIN in maca05's scene units, so
its placement line is `maca05 lip-icicles maca05-lip-icicles <ORIGIN> 0 0 0 1 ice ...`.

What it is: the rock lip over the frozen ride is the one overhang in the room that a cold wind would hang with ice.
Melt crept over the lip and froze on the way down. On top, a thin glaze; along the top edge (the lip's skyline from
both cameras) a rounded roll of ice, so the ice is seen to belong to the lip; down the sloped brow below it, a glaze
with flutes where the melt ran in channels, each fattening as it goes; and at the drip edge (the brow's foot, the lip's
most forward point) every flute runs on into a free-hanging icicle, with short ones from the glaze's lower lip between
them. A few curtains along the lip, the longest icicles in the middle of each; nothing over the rider's head. Toward a
curtain's ends (a few scene units, however short the curtain) the crest thins out raggedly and the glaze breaks down
the brow into fingers of uneven length with bare rock between them, so no curtain ends in a square cut.

Round 1 (this file before lane B550's round-2 commit) hung the icicles from the lip's lower face alone: the skyline is
the top of a brow about 6 units tall, so from both cameras they started well below it and read as stuck to the wall.

No game data is read: PROFILE holds the lip's cross-sections measured once from the room, and HEADROOM the lowest a tip
may hang over the ride. Everything else comes from the seed.
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import heromesh as H  # noqa: E402

import bmesh  # noqa: E402

NAME = "maca05-lip-icicles"
ORIGIN = (-670.0, 50.0, 264.0)

# The lip's cross-sections (maca05 scene units: Unity world x, y up, z toward the rock face), every 2 units along x:
# x, then the rock's outline as (y, z) pairs from under the drip edge, up the brow, over the top edge and about 2
# units back onto the top (a few nodes each, within 0.06 of the rock).
PROFILE = [
    (-592, (52.6, 255.7, 53.7, 254.8, 55.0, 254.7, 55.1, 254.7, 56.3, 254.7, 59.5, 256.2, 60.2, 261.3, 60.2, 261.5,
        60.2, 263.3)),
    (-594, (51.6, 255.6, 53.7, 253.7, 54.1, 253.7, 56.3, 253.7, 59.5, 255.5, 60.2, 260.6, 60.2, 260.9, 60.2, 262.6)),
    (-596, (51.3, 255.3, 53.8, 253.3, 56.3, 253.5, 59.5, 255.2, 60.1, 259.7, 60.2, 260.2, 60.1, 261.7)),
    (-598, (51.2, 255.4, 53.7, 253.2, 56.3, 253.4, 59.4, 255.0, 59.5, 255.1, 60.0, 259.1, 60.0, 259.4, 60.0, 261.1)),
    (-600, (51.2, 255.5, 53.7, 253.3, 56.3, 253.5, 56.8, 253.7, 59.4, 255.0, 59.5, 255.3, 59.9, 258.5, 59.9, 260.5)),
    (-602, (51.1, 255.8, 53.6, 253.5, 55.3, 253.7, 56.2, 253.6, 57.4, 254.0, 59.4, 255.1, 59.7, 257.1, 59.8, 257.6,
        59.8, 259.1)),
    (-604, (53.6, 253.8, 54.8, 253.9, 56.1, 253.8, 56.2, 253.8, 58.1, 254.4, 59.4, 255.1, 59.6, 256.5, 59.6, 257.0,
        59.7, 258.5)),
    (-606, (53.6, 254.1, 54.3, 254.1, 56.1, 253.9, 58.7, 254.8, 59.4, 255.2, 59.5, 255.9, 59.5, 256.1, 59.5, 257.9)),
    (-608, (53.5, 254.3, 56.0, 254.1, 59.3, 255.2, 59.4, 255.3, 59.5, 257.4)),
    (-610, (54.8, 254.6, 57.3, 254.4, 59.4, 255.1, 59.5, 257.1)),
    (-612, (56.9, 255.0, 59.4, 255.0, 59.5, 255.6, 59.5, 257.6)),
    (-614, (57.0, 255.7, 59.5, 255.6, 59.6, 257.6)),
    (-616, (53.7, 257.1, 54.4, 256.9, 56.1, 256.2, 56.2, 256.2, 59.5, 256.3, 59.6, 257.0, 59.6, 259.0)),
    (-618, (53.7, 257.8, 56.1, 256.9, 56.2, 256.9, 59.6, 257.1, 59.7, 259.1)),
    (-620, (53.8, 258.8, 55.0, 258.4, 56.2, 258.1, 56.3, 258.1, 59.7, 258.4, 59.8, 260.4)),
    (-626, (52.7, 262.7, 53.7, 261.9, 55.2, 261.6, 56.5, 261.8, 58.2, 262.8, 59.9, 263.0, 60.0, 263.6, 60.0, 265.6)),
    (-628, (52.0, 263.8, 53.2, 263.3, 53.8, 262.8, 54.5, 262.7, 54.6, 262.7, 56.6, 263.0, 59.1, 264.5, 60.0, 264.6,
        60.1, 264.9, 60.1, 266.6)),
    (-630, (51.4, 264.9, 53.9, 263.8, 56.7, 264.2, 60.1, 266.2, 60.2, 268.2)),
    (-632, (51.4, 265.2, 53.9, 264.1, 56.7, 264.5, 60.1, 266.5, 60.2, 266.8, 60.2, 268.5)),
    (-634, (51.4, 265.5, 53.9, 264.4, 56.7, 264.8, 60.1, 266.8, 60.2, 267.1, 60.2, 268.8)),
    (-636, (51.5, 265.8, 54.0, 264.8, 56.7, 265.1, 60.2, 267.1, 60.2, 269.1)),
    (-638, (51.5, 266.1, 54.0, 265.1, 56.8, 265.4, 60.2, 267.4, 60.2, 269.4)),
    (-640, (51.5, 266.4, 54.0, 265.4, 56.8, 265.7, 60.2, 267.7, 60.2, 269.7)),
    (-642, (51.6, 266.7, 54.0, 265.7, 54.1, 265.7, 56.8, 266.0, 60.2, 268.0, 60.3, 270.0)),
    (-644, (51.6, 267.0, 54.1, 266.0, 56.8, 266.3, 60.2, 268.3, 60.3, 268.5, 60.3, 270.3)),
    (-646, (51.6, 267.3, 54.1, 266.3, 56.9, 266.6, 60.2, 268.5, 60.3, 268.8, 60.3, 270.5)),
    (-648, (51.6, 267.6, 54.1, 266.6, 56.9, 266.9, 60.3, 268.9, 60.3, 270.9)),
    (-650, (51.7, 267.7, 54.1, 266.8, 54.2, 266.8, 56.9, 267.1, 60.3, 269.0, 60.3, 271.0)),
    (-652, (51.6, 267.5, 54.1, 266.5, 56.9, 266.8, 60.3, 268.8, 60.3, 270.8)),
    (-654, (51.6, 267.2, 54.1, 266.2, 56.8, 266.5, 60.2, 268.4, 60.3, 268.7, 60.3, 270.4)),
    (-656, (51.6, 266.9, 54.0, 265.9, 54.1, 265.9, 56.8, 266.2, 60.2, 268.2, 60.3, 270.2)),
    (-658, (51.5, 266.6, 54.0, 265.6, 56.8, 265.9, 60.2, 267.9, 60.3, 269.9)),
    (-660, (51.5, 266.3, 54.0, 265.3, 56.8, 265.6, 60.2, 267.6, 60.2, 269.6)),
    (-662, (51.5, 266.0, 54.0, 265.0, 56.7, 265.3, 60.2, 267.3, 60.2, 269.3)),
    (-664, (51.5, 265.6, 53.9, 264.7, 54.0, 264.7, 56.7, 265.0, 60.2, 267.0, 60.2, 269.0)),
    (-666, (51.4, 265.4, 53.9, 264.4, 56.7, 264.7, 60.1, 266.7, 60.2, 266.9, 60.2, 268.7)),
    (-668, (51.4, 265.1, 53.9, 264.1, 56.7, 264.4, 60.1, 266.4, 60.2, 268.4)),
    (-670, (51.4, 264.5, 53.6, 263.6, 53.9, 263.4, 56.4, 263.8, 56.6, 263.7, 59.8, 265.5, 60.1, 265.6, 60.2, 267.6)),
    (-672, (51.3, 263.8, 53.2, 263.0, 53.8, 262.4, 55.8, 262.6, 56.6, 262.5, 59.2, 264.0, 60.0, 264.1, 60.1, 266.1)),
    (-674, (53.9, 261.3, 55.3, 261.5, 56.4, 261.3, 56.5, 261.3, 58.5, 262.4, 59.9, 262.6, 60.0, 264.6)),
    (-676, (53.9, 260.3, 54.8, 260.4, 56.4, 260.0, 57.9, 260.9, 59.8, 261.0, 59.9, 263.0)),
    (-678, (53.8, 259.2, 54.2, 259.3, 56.3, 258.8, 57.3, 259.4, 59.7, 259.5, 59.8, 260.5, 59.8, 262.5)),
    (-680, (53.7, 258.2, 56.2, 257.6, 56.6, 257.8, 59.6, 258.0, 59.7, 258.3, 59.7, 260.3)),
    (-682, (53.7, 257.2, 55.9, 256.6, 56.2, 256.6, 59.5, 256.7, 59.6, 256.7, 59.7, 258.7)),
    (-684, (53.6, 256.4, 55.2, 256.0, 56.1, 256.0, 58.6, 256.1, 59.5, 256.4, 59.6, 258.4)),
    (-686, (53.6, 255.7, 54.5, 255.5, 56.1, 255.4, 57.7, 255.4, 59.5, 256.1, 59.5, 258.1)),
    (-688, (53.6, 254.9, 56.1, 254.8, 56.9, 254.8, 59.4, 255.7, 59.5, 257.7)),
    (-690, (53.5, 254.4, 56.0, 254.2, 56.1, 254.2, 59.4, 255.4, 59.5, 257.4)),
    (-692, (53.1, 254.4, 53.4, 254.2, 55.6, 254.0, 56.0, 254.0, 59.1, 255.1, 59.4, 255.2, 59.5, 257.2)),
    (-736, (51.6, 265.9, 52.7, 265.9, 54.1, 265.3, 56.1, 265.6, 57.0, 265.9, 60.1, 268.7, 60.1, 270.7)),
    (-738, (51.6, 266.8, 53.3, 266.8, 54.1, 266.5, 55.1, 266.6, 56.9, 267.1, 60.2, 270.1, 60.2, 272.1)),
    (-740, (51.5, 268.0, 54.0, 267.6, 56.8, 268.4, 60.2, 271.4, 60.3, 271.6, 60.3, 273.4)),
    (-742, (51.3, 269.5, 51.6, 269.3, 53.8, 269.0, 56.8, 269.7, 59.7, 272.3, 60.3, 272.6, 60.3, 274.6)),
    (-744, (51.0, 271.1, 51.6, 270.6, 53.5, 270.3, 54.0, 270.4, 56.1, 271.0, 56.8, 271.1, 59.3, 273.3, 60.3, 273.9,
        60.4, 274.1, 60.4, 275.9)),
    (-746, (50.7, 272.7, 51.5, 272.0, 53.1, 271.7, 53.2, 271.7, 54.0, 271.8, 55.8, 272.3, 56.8, 272.4, 59.0, 274.4,
        60.4, 275.1, 60.4, 277.1)),
    (-748, (50.4, 274.2, 51.5, 273.3, 52.8, 273.1, 52.9, 273.1, 54.0, 273.2, 55.5, 273.6, 56.9, 273.8, 58.7, 275.4,
        60.4, 276.4, 60.5, 276.6, 60.5, 278.4)),
    (-750, (50.1, 275.8, 51.5, 274.6, 52.5, 274.5, 52.6, 274.5, 54.0, 274.6, 55.2, 274.9, 56.9, 275.1, 58.4, 276.5,
        60.5, 277.6, 60.5, 279.6)),
    (-752, (49.8, 277.4, 51.5, 276.0, 52.2, 275.8, 52.3, 275.8, 54.0, 276.0, 54.9, 276.2, 56.9, 276.5, 58.0, 277.5,
        60.5, 278.9, 60.6, 279.1, 60.6, 280.9)),
    (-754, (49.5, 279.0, 51.6, 277.3, 52.0, 277.2, 54.0, 277.4, 56.9, 277.9, 57.7, 278.5, 60.6, 280.1, 60.6, 282.1)),
    (-756, (49.2, 280.6, 51.6, 278.6, 51.7, 278.6, 54.0, 278.8, 56.9, 279.2, 57.4, 279.6, 60.6, 281.3, 60.7, 281.6,
        60.7, 282.1, 60.6, 283.3)),
    (-758, (49.0, 281.6, 51.5, 279.7, 57.0, 280.6, 60.7, 282.6, 60.6, 284.6)),
    (-760, (49.0, 282.3, 50.7, 281.0, 51.5, 280.6, 56.9, 281.3, 60.6, 283.4, 60.7, 283.6, 60.5, 285.4)),
]

# The lowest an icicle tip may hang (36 units over the ride within 40 units of it): (x, height), changes along x.
HEADROOM = [(-592, 36.5), (-608, 36.2), (-628, 35.6), (-676, 36.2), (-692, 36.5), (-708, 36.4), (-732, 32.3),
            (-740, 31.9), (-744, 31.7), (-748, 31.6), (-752, 31.5), (-756, 31.4), (-760, 31.0)]

# The curtains (scene units): centre x, half width, strength 0..1, the longest icicle in it.
# The near one hangs into the near frame's top right; the main one fills the deepest overhang; a short one ties them
# to the far end. Nothing over the rider's head (x -690..-735 is in front of the hero's head in the game shot).
CURTAINS = [
    (-607.0, 11.0, 0.95, 14.0),
    (-650.0, 22.0, 1.00, 16.0),
    (-682.0, 6.0, 0.70, 9.0),
    (-748.0, 10.0, 0.55, 6.0),
]

# Where a cross-section is sampled, as (part, value) in scene units along the rock's outline: "u" under the drip edge
# (value below it), "b" up the brow (value a share of the brow), "r" round the top edge and "t" back on the top (value
# from the edge). Every column of the glaze uses the same list, so neighbouring columns join.
SAMPLES = [("u", -0.5), ("u", -0.22), ("b", 0.0), ("b", 0.12), ("b", 0.26), ("b", 0.4), ("b", 0.54), ("b", 0.68),
           ("b", 0.8), ("b", 0.9), ("r", -0.15), ("r", 0.0), ("r", 0.2), ("t", 0.5), ("t", 0.85), ("t", 1.25)]
COLUMN = 0.5        # scene units between the glaze's columns along the lip
END = 3.5           # scene units over which a curtain's end breaks into fingers (at least; a long one takes 0.3 hw)
END_OUT = 0.8       # how far past its half width a curtain's crest may run out
MARGIN = 1.5        # the glaze's grid runs this far past the half width, so the ragged ends have room


class Section:
    """One measured cross-section: its outline as a polyline in (y, z), the drip edge (the lowest point of the brow's
    foot, before the underside turns back) and the top edge (where the outline turns from rising to running back)."""

    def __init__(self, x, flat):
        self.x = x
        self.pts = [(flat[i], flat[i + 1]) for i in range(0, len(flat), 2)]
        pts = self.pts
        zmin = min(z for _, z in pts)
        self.drip = min((i for i, (y, z) in enumerate(pts) if z - zmin <= 0.6), key=lambda i: pts[i][0])
        self.edge = len(pts) - 1
        for k in range(self.drip, len(pts) - 1):
            dy, dz = pts[k + 1][0] - pts[k][0], pts[k + 1][1] - pts[k][1]
            if dy < 0.4 * abs(dz):
                self.edge = k
                break
        self.cum = [0.0]
        for a, b in zip(pts, pts[1:]):
            self.cum.append(self.cum[-1] + math.hypot(b[0] - a[0], b[1] - a[1]))
        self.s_drip, self.s_edge = self.cum[self.drip], self.cum[self.edge]

    def at(self, s):
        """The outline's point at arc length s, run on straight past its ends (under the drip, down and back)."""
        pts, cum = self.pts, self.cum
        if s <= cum[0]:
            if self.drip == 0:
                return (pts[0][0] - 0.6 * (cum[0] - s), pts[0][1] + 0.8 * (cum[0] - s))
            a, b = pts[0], pts[1]
            t = (s - cum[0]) / max(cum[1] - cum[0], 1e-6)
            return (H.lerp(a[0], b[0], t), H.lerp(a[1], b[1], t))
        for i in range(len(pts) - 1):
            if s <= cum[i + 1] or i == len(pts) - 2:
                t = (s - cum[i]) / max(cum[i + 1] - cum[i], 1e-6)
                a, b = pts[i], pts[i + 1]
                return (H.lerp(a[0], b[0], t), H.lerp(a[1], b[1], t))
        return pts[-1]

    def sample(self, part, value):
        """(y, z), the outward normal (ny, nz) toward the open air, and (from the drip, from the edge, brow share)."""
        brow = max(self.s_edge - self.s_drip, 0.5)
        s = {"u": self.s_drip + value, "b": self.s_drip + value * (brow - 0.3),
             "r": self.s_edge + value, "t": self.s_edge + value}[part]
        y, z = self.at(s)
        y0, z0 = self.at(s - 0.25)
        y1, z1 = self.at(s + 0.25)
        dy, dz = y1 - y0, z1 - z0
        ln = math.hypot(dy, dz) or 1.0
        # the outline runs up and back from the drip edge: its outward normal is forward (-z) and up
        return (y, z), (dz / ln, -dy / ln), (s - self.s_drip, s - self.s_edge, H.clamp01((s - self.s_drip) / brow))


SECTIONS = [Section(x, flat) for x, flat in PROFILE]
SECTIONS.sort(key=lambda sc: sc.x)


def section_pair(x):
    """The two measured sections either side of x (2 units apart) and the share of the way between them."""
    xs = [sc.x for sc in SECTIONS]
    if x <= xs[0]:
        return SECTIONS[0], SECTIONS[0], 0.0
    if x >= xs[-1]:
        return SECTIONS[-1], SECTIONS[-1], 0.0
    for a, b in zip(SECTIONS, SECTIONS[1:]):
        if a.x <= x <= b.x:
            if b.x - a.x > 3.0:
                raise SystemExit("x %.1f falls in a gap in PROFILE (%d..%d)" % (x, a.x, b.x))
            return a, b, (x - a.x) / max(b.x - a.x, 1e-6)
    return SECTIONS[-1], SECTIONS[-1], 0.0


def sample_at(x, part, value):
    """A cross-section sample at any x, between the two measured ones."""
    a, b, t = section_pair(x)
    pa, na, ka = a.sample(part, value)
    pb, nb, kb = b.sample(part, value)
    p = tuple(H.lerp(u, v, t) for u, v in zip(pa, pb))
    n = tuple(H.lerp(u, v, t) for u, v in zip(na, nb))
    ln = math.hypot(*n) or 1.0
    k = tuple(H.lerp(u, v, t) for u, v in zip(ka, kb))
    return p, (n[0] / ln, n[1] / ln), k


def headroom(x):
    """The lowest a tip may hang at x (the higher of the two nearest change points: the safe side)."""
    best = HEADROOM[0][1]
    for (xa, ha), (xb, hb) in zip(HEADROOM, HEADROOM[1:]):
        if xb <= x <= xa:
            return max(ha, hb)
    return best


def scene(x, p):
    """A cross-section point (y, z) at x to the piece's Blender metres."""
    return H.scene_to_blender(ORIGIN, (x, p[0], p[1]))


class Curtain:
    """One curtain: how much of the lip the glaze covers along x, its icicles (flutes feed the large ones)."""

    def __init__(self, spec, rng, seed):
        self.cx, self.hw, self.strength, self.longest = spec
        self.edge_noise = H.value_noise_1d(seed * 31 + 1)
        self.base_noise = H.value_noise_1d(seed * 31 + 2)
        self.roll_noise = H.value_noise_1d(seed * 31 + 3)
        self.back_noise = H.value_noise_1d(seed * 31 + 4)
        self.tongue_noise = H.value_noise_1d(seed * 31 + 5)
        self.crest_noise = H.value_noise_1d(seed * 31 + 6)
        self.flutes = []      # (x, R, L): an icicle fed by a flute down the brow
        self.small = []       # (x, R, L): a short one from the glaze's lower lip
        self.place(rng)

    def cover(self, x, brow=0.0):
        """How much glaze lies at x, at a share of the brow (0 the drip edge, 1 the top edge). The glaze reaches
        furthest along the crest, where it came over; toward its ends it breaks down the brow into fingers of uneven
        length with bare rock between them, so an end is a ragged run of ice down the rock, never a square cut.

        The end zone is measured in scene units (END, or a share of a long curtain), so a short curtain and the first
        and last stretch of a long one break up as much as a long one's middle does. Over it the crest thins out
        raggedly (the roll ends where the melt stopped coming over) and below it each finger runs its own way down
        the brow, the longest well in from the end, only the longest reaching the drip edge to feed an icicle."""
        u = self.end_u(x)
        crest = H.smoothstep(0.0, 0.2, u + 0.15 * self.crest_noise(x / 0.6))
        finger = H.smoothstep(-0.2, 0.25, self.tongue_noise(x / 0.7))     # a finger here, or rock between two
        length = 0.3 + 0.7 * (0.5 + 0.5 * self.crest_noise(x / 0.45 + 7.3))
        part = 0.12 + finger * length * (0.35 + 0.95 * H.clamp01(u))     # share of the brow this finger runs down
        reach = H.lerp(part, 1.4, H.smoothstep(0.45, 1.25, u))
        depth = 1.0 - H.clamp01(brow)
        return crest * (1.0 - H.smoothstep(reach - 0.12, reach + 0.02, depth))

    def end_u(self, x):
        """How far in from the curtain's end x lies, in end zones (0 the end, 1 a whole zone in), a little ragged."""
        e = self.hw + END_OUT - abs(x - self.cx)                # scene units in from the end
        return e / max(END, 0.3 * self.hw) + 0.1 * self.edge_noise(x / 2.3)

    def place(self, rng):
        """The large icicles left to right, spaced by their sizes; then the short ones in the gaps between them."""
        x = self.cx - self.hw * 0.86 + rng.uniform(0.0, 1.5)
        prev_r = 0.0
        while x < self.cx + self.hw * 0.86:
            centre_w = 1.0 - H.smoothstep(0.0, 1.0, abs(x - self.cx) / self.hw)
            top = self.longest * (0.4 + 0.6 * centre_w)
            L = 2.5 + (top - 2.5) * rng.random() ** 1.5
            (y, _), _, _ = sample_at(x, "b", 0.0)
            L = min(L, y - headroom(x) - 1.0)
            R = 0.1 * L ** 0.72 + 0.16
            if self.cover(x) > 0.55 and L >= 2.0 and rng.random() < 0.55 + 0.45 * self.strength:
                self.flutes.append((x, R, L))
                prev_r = R
            x += (prev_r + R) * 1.35 + rng.uniform(0.6, 2.6) * (1.6 - self.strength)
        x = self.cx - self.hw
        while x < self.cx + self.hw:
            x += rng.uniform(0.55, 1.3)
            c = self.cover(x)
            if c < 0.35 or any(abs(x - fx) < fr * 1.35 + 0.3 for fx, fr, _ in self.flutes):
                continue
            L = rng.uniform(0.6, 1.2) + rng.random() ** 2 * 3.0 * c
            (y, _), _, _ = sample_at(x, "b", 0.0)
            L = min(L, y - headroom(x) - 1.0)
            if L >= 0.5:
                self.small.append((x, 0.06 * L ** 0.8 + 0.12, L))

    def flute(self, x):
        """The flutes' extra thickness at x (scene units) where they meet the drip edge."""
        f = 0.0
        for fx, R, _ in self.flutes:
            w = 1.35 * R
            d = abs(x - fx) / w
            if d < 1.0:
                f = max(f, 1.25 * R * (1.0 - d * d) ** 1.5)
        return f

    def thickness(self, x, k):
        """The glaze's thickness over the rock (scene units, below 0 sunk into it) and (thin, open) for its colour."""
        from_drip, from_edge, brow = k
        cov = self.cover(x, brow)
        base = 0.2 * (0.8 + 0.4 * (0.5 + 0.5 * self.base_noise(x / 1.7)))
        roll_k = 0.7 + 0.6 * (0.5 + 0.5 * self.roll_noise(x / 2.9))
        back = 0.6 + 0.6 * (0.5 + 0.5 * self.back_noise(x / 3.1))
        # toward an end the glaze on top draws back to the crest too, unevenly, so the top has no square corner
        back *= H.lerp(0.3, 1.0, H.smoothstep(0.0, 1.0, self.end_u(x) + 0.25 * self.back_noise(x / 0.7 + 3.1)))
        roll = 0.28 * roll_k * math.exp(-(from_edge / 0.3) ** 2)
        roll *= H.lerp(0.45, 1.0, H.smoothstep(0.0, 1.0, self.end_u(x)))   # the roll thins out toward an end
        if from_drip < 0.0:                                   # under the drip edge: thins into the rock
            g = H.lerp(base, -0.12, H.clamp01(-from_drip / 0.5))
            grow = 1.0 - 0.6 * H.clamp01(-from_drip / 0.5)
        elif from_edge <= 0.0:                                # the brow
            g = base * (1.0 + 0.3 * (1.0 - brow)) + roll
            grow = (1.0 - brow) ** 1.2
        else:                                                 # back on the top
            g = (0.16 + roll) * (1.0 - H.smoothstep(0.2, back, from_edge)) - 0.12 * H.smoothstep(0.7 * back, back,
                                                                                              from_edge)
            grow = 0.0
        fl = self.flute(x) * grow
        th = H.lerp(-0.12, g + fl, cov)
        crest = math.exp(-(from_edge / 0.3) ** 2)
        thin = 0.5 + 0.25 * crest - 0.25 * min(1.0, fl / 0.6) + (0.12 if from_edge > 0.0 else 0.0)
        # a thin skin of ice at the glaze's margins lets the dark rock show through: deeper, darker
        thin = H.lerp(0.12, thin, H.smoothstep(0.15, 0.75, cov))
        open_ = H.lerp(0.45, 0.8 + 0.2 * max(crest, min(1.0, fl / 0.3)), H.smoothstep(0.3, 0.8, cov))
        if from_drip < 0.0:
            open_ *= 0.8
        return th, (H.clamp01(thin), H.clamp01(open_), 0.0)


def glaze(bm, info, curtain):
    """The curtain's glaze: a sheet over the rock, columns along x, each down the same SAMPLES of the outline."""
    # columns every COLUMN, twice as close over the ends so the fingers there keep their shape
    xs, x = [], curtain.cx - curtain.hw - MARGIN
    while x < curtain.cx + curtain.hw + MARGIN + 1e-6:
        xs.append(x)
        x += COLUMN * (0.5 if abs(x - curtain.cx) > curtain.hw - max(END, 0.3 * curtain.hw) else 1.0)
    grid = []
    for x in xs:
        col = []
        for part, value in SAMPLES:
            p, n, k = sample_at(x, part, value)
            th, colour = curtain.thickness(x, k)
            v = bm.verts.new(scene(x, (p[0] + n[0] * th, p[1] + n[1] * th)))
            info[v] = ("sheet",) + colour
            col.append(v)
        grid.append(col)
    # x rises along the columns and the outline rises along each: (x, up) gives the outward face (forward and up)
    for a, b in zip(grid, grid[1:]):
        for i in range(len(SAMPLES) - 1):
            bm.faces.new((a[i], b[i], b[i + 1], a[i + 1]))
    return (len(xs) - 1) * (len(SAMPLES) - 1)


def icicles(bm, info, curtain, rng):
    """Each flute runs on into a hanging icicle at the drip edge; the short ones hang from the glaze's lower lip."""
    faces = []
    for (x, R, L), fed in [(f, True) for f in curtain.flutes] + [(s, False) for s in curtain.small]:
        p, n, _ = sample_at(x, "b", 0.0)
        off = 0.18 + 0.6 * R if fed else 0.12 + 0.6 * R
        root = scene(x, (p[0] + n[0] * off, p[1] + n[1] * off))
        sides = 7 if R > 0.75 else 6 if R > 0.45 else 5
        lean = (rng.gauss(0, 0.02), rng.gauss(0, 0.02))
        before = len(bm.faces)
        H.icicle(bm, info, rng, root, L / H.UNITS_PER_METRE, R / H.UNITS_PER_METRE, sides, lean,
                 lift=(0.04 + 0.7 * R) / H.UNITS_PER_METRE)
        bm.faces.ensure_lookup_table()
        faces.extend(bm.faces[before:])
    return faces


def colour_for(info):
    kind = info[0]
    if kind == "icicle":
        return H.icicle_colour(info)
    if kind == "sheet":
        return info[1:]
    return (0.0, 0.3, 0.0)


def build(seed):
    H.clear_scene()
    rng = random.Random(seed)
    bm = bmesh.new()
    info = {}
    curtains = [Curtain(spec, rng, seed + i) for i, spec in enumerate(CURTAINS)]
    icicle_faces = []
    for c in curtains:
        glaze(bm, info, c)
        icicle_faces.extend(icicles(bm, info, c, rng))
    bmesh.ops.recalc_face_normals(bm, faces=icicle_faces)
    piece = H.Piece(NAME)
    bm.verts.index_update()
    keyed = {v.index: info.get(v, ("inside",)) for v in bm.verts}
    me = __import__("bpy").data.meshes.new(NAME)
    bm.to_mesh(me)
    bm.free()
    order = iter(range(len(me.vertices)))

    def colour_of(co, n, _it=order):
        return colour_for(keyed[next(_it)])

    piece.add_mesh(me, colour_of)
    count = sum(len(c.flutes) + len(c.small) for c in curtains)
    fluted = sum(len(c.flutes) for c in curtains)
    return piece, count, fluted, me


def preview(me, path, eye, target, fov):
    """A quick Cycles look at the piece from a camera, over a stand-in for the rock built from PROFILE."""
    bm = bmesh.new()
    rows = []
    extra = [("u", -2.0)] + SAMPLES + [("t", 2.0)]
    for sc in SECTIONS:
        rows.append((sc.x, [bm.verts.new(scene(sc.x, sc.sample(part, value)[0])) for part, value in extra]))
    for (xa, a), (xb, b) in zip(rows, rows[1:]):
        if xb - xa > 3.0:
            continue
        for k in range(len(a) - 1):
            bm.faces.new((a[k], b[k], b[k + 1], a[k + 1]))
    H.render_preview(me, bm, ORIGIN, eye, target, fov, path)


def main():
    a = H.args({"out": "", "seed": 5, "name": NAME, "preview": "", "eye": "-534.9,7.0,160.4",
                "target": "-624.4,16.1,203.9", "fov": 33.4})
    if not a["out"]:
        raise SystemExit("--out DIR is required")
    piece, count, fluted, me = build(a["seed"])
    path = os.path.join(a["out"], a["name"] + ".txt")
    H.write_mesh(piece, path, ["lane B550 icicle_fringe.py round 2, seed %d: a glaze over the lip's top edge and brow, "
                               "%d icicles (%d fed by flutes) in %d curtains under maca05's lip"
                               % (a["seed"], count, fluted, len(CURTAINS)),
                               "origin (maca05 scene units): %g %g %g" % ORIGIN])
    H.report(piece, path)
    if a["preview"]:
        eye = tuple(float(v) for v in a["eye"].split(","))
        target = tuple(float(v) for v in a["target"].split(","))
        preview(me, a["preview"], eye, target, a["fov"])


main()
