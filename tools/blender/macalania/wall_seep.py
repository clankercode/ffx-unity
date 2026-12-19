"""FFXU lane B550: maca03's frozen seep down the right-hand wall of the gorge (Blender 5, headless).

    blender -b --factory-startup -P tools/blender/macalania/wall_seep.py -- --out DIR [--seed N(3)] [--ledges N(3)]
        [--name NAME] [--preview PNG --eye " x,y,z" --target " x,y,z" --fov DEG]

(a leading space keeps a negative coordinate list from being read as a flag)

Writes DIR/maca03-wall-seep.txt (FloraHeroes' text mesh). The piece's origin is ORIGIN in maca03's scene units, so its
placement line is `maca03 wall-seep maca03-wall-seep <ORIGIN> 0 0 0 1 wall texscale=6 clear=0.5` (its foot comes within
a metre of the walked floor's edge, on the slope the walk mesh never reaches). It wears the wall skin, the room's own
blue rock material: the ice skin there is the lake floor's, lit by the floor's light, and on this wall it read teal.

What it is: the gorge's right-hand wall is the largest surface in the game camera's shot and the plainest, one dark
slab from the save sphere to the frame's edge. Melt from the snow on its top came over the rim at a low notch and froze
on the way down: a glaze a few centimetres thick, fluted where the water ran in channels, spreading as it falls,
stepping out in low frozen ledges where the flow paused (each hung with short candles), and ending above the wall's
foot in rounded tongues, lower where a channel carried more water. Over the rim it shows only as a thin rounded lip;
two thin runners came down beside it. The default `--ledges 3` builds the three ledges the room ships (the owner's
pick from the B550 gallery, option A, lane B561); `--ledges 0` builds the plain fluted sheet (option B).

The camera sees this wall at a grazing angle (about 20 degrees off its face), so relief out of the wall shows nearly
four times larger than width along it: the piece is built for that view, its shapes are ribs and ledges that read in
profile, not detail on the face.

No game data is read: FACE, RIM and TOP hold the few numbers measured once from the room (where the wall's face runs on
a 2-unit grid, how its rim rounds over, the height of its top). Everything else comes from the seed.
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import heromesh as H  # noqa: E402

import bmesh  # noqa: E402
from mathutils import Vector  # noqa: E402

NAME = "maca03-wall-seep"
ORIGIN = (66.0, 42.0, -520.0)

# maca03 scene units (Unity world: x into the wall, y up, z along it toward the far end of the gorge). The wall's face:
# x at heights 24, 26 .. 60 (rows) and z -498, -500 .. -540 (columns); None where a row's ray finds no face (the foot's
# fillet turns into the floor there).
FACE_Z0, FACE_DZ = -498.0, -2.0
FACE_Y0, FACE_DY = 24.0, 2.0
FACE_X = [
    (61.9, 62.3, 62.7, 63.1, 63.6, 62.8, 61.6, 60.4, 59.2, 58.0, 56.7,
     55.4, None, None, None, None, None, None, None, None, None, None),  # y 24
    (62.7, 63.1, 63.6, 64.0, 64.5, 64.7, 64.7, 64.8, 64.8, 64.8, 64.9,
     64.9, 64.1, 62.9, 61.6, 60.2, 58.9, 57.5, 56.2, None, None, None),  # y 26
    (63.3, 63.8, 64.3, 64.7, 65.2, 65.4, 65.4, 65.4, 65.5, 65.5, 65.6,
     65.6, 65.7, 65.8, 65.9, 65.9, 65.9, 65.9, 65.8, 65.0, 63.9, 62.8),  # y 28
    (64.0, 64.5, 64.9, 65.4, 65.9, 66.1, 66.2, 66.3, 66.3, 66.4, 66.5,
     66.6, 66.7, 66.8, 66.9, 67.0, 66.9, 66.9, 66.8, 66.8, 66.7, 66.7),  # y 30
    (64.2, 64.7, 65.2, 65.6, 66.1, 66.3, 66.4, 66.5, 66.6, 66.7, 66.8,
     66.9, 66.7, 66.8, 66.9, 67.0, 67.0, 67.0, 66.9, 66.9, 66.9, 66.9),  # y 32
    (64.2, 64.7, 65.2, 65.6, 66.1, 66.3, 66.4, 66.5, 66.6, 66.7, 66.8,
     66.9, 67.0, 67.1, 67.1, 67.2, 67.3, 67.4, 67.5, 67.3, 67.4, 67.4),  # y 34
    (64.1, 64.6, 65.1, 65.6, 66.1, 66.3, 66.4, 66.5, 66.6, 66.7, 66.8,
     66.9, 67.0, 67.1, 67.1, 67.2, 67.3, 67.4, 67.5, 67.6, 67.7, 67.7),  # y 36
    (64.1, 64.6, 65.1, 65.6, 66.1, 66.3, 66.4, 66.5, 66.6, 66.7, 66.8,
     66.9, 67.0, 67.1, 67.1, 67.2, 67.3, 67.4, 67.5, 67.6, 67.7, 67.7),  # y 38
    (64.1, 64.6, 65.1, 65.6, 66.1, 66.3, 66.4, 66.5, 66.6, 66.7, 66.8,
     66.9, 67.0, 67.1, 67.1, 67.2, 67.3, 67.4, 67.5, 67.6, 67.7, 67.7),  # y 40
    (64.1, 64.6, 65.1, 65.6, 66.1, 66.3, 66.4, 66.5, 66.6, 66.7, 66.8,
     66.9, 67.0, 67.1, 67.1, 67.2, 67.3, 67.4, 67.5, 67.6, 67.7, 67.7),  # y 42
    (63.9, 64.4, 64.9, 65.4, 65.9, 66.1, 66.2, 66.3, 66.4, 66.5, 66.6,
     66.7, 66.8, 66.9, 67.0, 67.1, 67.2, 67.3, 67.3, 67.4, 67.5, 67.6),  # y 44
    (63.9, 64.4, 64.9, 65.4, 65.9, 66.1, 66.2, 66.3, 66.4, 66.5, 66.6,
     66.7, 66.8, 66.9, 67.0, 67.1, 67.2, 67.3, 67.3, 67.4, 67.5, 67.6),  # y 46
    (63.9, 64.4, 64.9, 65.4, 65.9, 66.1, 66.2, 66.3, 66.4, 66.5, 66.6,
     66.7, 66.8, 66.9, 67.0, 67.1, 67.2, 67.3, 67.3, 67.4, 67.5, 67.6),  # y 48
    (63.8, 64.3, 64.8, 65.3, 65.8, 66.0, 66.1, 66.2, 66.3, 66.4, 66.5,
     66.6, 66.7, 66.8, 66.9, 67.0, 67.1, 67.2, 67.2, 67.3, 67.4, 67.5),  # y 50
    (63.7, 64.2, 64.7, 65.1, 65.6, 65.9, 66.0, 66.1, 66.2, 66.3, 66.4,
     66.5, 66.6, 66.7, 66.8, 66.9, 67.0, 67.0, 67.1, 67.2, 67.3, 67.4),  # y 52
    (63.5, 64.0, 64.5, 65.0, 65.5, 65.8, 65.9, 66.0, 66.1, 66.2, 66.3,
     66.4, 66.5, 66.6, 66.7, 66.8, 66.9, 66.9, 67.0, 67.1, 67.2, 67.3),  # y 54
    (63.4, 63.9, 64.4, 64.9, 65.4, 65.6, 65.7, 65.8, 65.9, 66.0, 66.2,
     66.3, 66.4, 66.5, 66.6, 66.7, 66.7, 66.8, 66.9, 67.0, 67.1, 67.2),  # y 56
    (63.7, 64.2, 64.6, 65.1, 65.6, 65.8, 65.9, 66.0, 66.1, 66.2, 66.3,
     66.4, 66.5, 66.6, 66.8, 66.9, 66.9, 67.0, 67.1, 67.2, 67.3, 67.4),  # y 58
    (63.9, 64.4, 64.9, 65.3, 65.8, 66.0, 66.1, 66.2, 66.3, 66.4, 66.6,
     66.7, 66.8, 66.9, 67.0, 67.1, 67.1, 67.2, 67.3, 67.4, 67.5, 67.6),  # y 60
]
# The rim, per column: the face's x at heights 60.5 and 61 (where it rounds over), and the height of the wall's top.
RIM_X = (
    (64.7, 65.0, 65.4, 65.8, 66.2, 66.3, 66.4, 66.6, 66.7, 66.8, 66.9,
     67.0, 67.1, 67.2, 67.3, 67.4, 67.5, 67.6, 67.7, 67.8, 67.8, 67.9),  # y 60.5
    (68.2, 68.1, 67.9, 67.8, 67.7, 67.7, 67.9, 68.0, 68.1, 68.2, 68.4,
     68.5, 68.6, 68.7, 68.9, 69.0, 69.1, 69.2, 69.3, 69.4, 69.5, 69.6),  # y 61
)
TOP_Y = (60.8, 61.0, 61.1, 61.2, 61.3, 61.3, 61.3, 61.3, 61.3, 61.3, 61.3,
         61.3, 61.3, 61.3, 61.3, 61.3, 61.2, 61.2, 61.2, 61.2, 61.2, 61.2)
NCOL = len(TOP_Y)

# Where the melt came over (z) and the heights it paused at (the ledges, top down); scene units.
NOTCH_Z = -521.0
RIM_V = 61.0          # v (the surface's own height coordinate) where the face meets the rim; above it v runs over the top
LEDGES = (51.0, 41.5, 33.0)
SINK = 0.45           # how far the piece's edge dives into the rock, so no edge of it ever shows
EDGE = 0.22           # the least thickness of ice that shows: a film edge, never a smear that flickers with the rock
SPECK = 12            # a part of the sheet with fewer cells than this is dropped as a stray chip
FOOT_X = 60.0         # below the wall's foot the face table runs out into the floor's fillet: the ice stops there


def column_profile(j):
    """The wall at column j as (v, x, y) nodes, bottom up: the face rows, the rim, then a few units over the top."""
    nodes = []
    for i, row in enumerate(FACE_X):
        x = row[j]
        if x is None or x < FOOT_X:
            if nodes:
                raise SystemExit("FACE column %d has a gap above its foot" % j)
            continue
        y = FACE_Y0 + FACE_DY * i
        nodes.append((y, x, y))
    r05, r1, top = RIM_X[0][j], RIM_X[1][j], TOP_Y[j]
    nodes += [(60.5, r05, 60.5), (RIM_V, r1, RIM_V), (RIM_V + 1.5, r1 + 1.5, top - 0.05), (RIM_V + 6.0, r1 + 6.0, top)]
    return nodes


PROFILES = [column_profile(j) for j in range(NCOL)]


def profile_at(prof, v):
    if v < prof[0][0] - 1e-6:
        return None
    for a, b in zip(prof, prof[1:]):
        if v <= b[0]:
            t = (v - a[0]) / (b[0] - a[0])
            return H.lerp(a[1], b[1], t), H.lerp(a[2], b[2], t)
    return prof[-1][1], prof[-1][2]


def wall(z, v):
    """The rock's surface at (z, v) in scene units, or None where the table has no face (below the foot)."""
    fj = (z - FACE_Z0) / FACE_DZ
    j0 = max(0, min(NCOL - 2, int(math.floor(fj))))
    t = max(0.0, min(1.0, fj - j0))
    a = profile_at(PROFILES[j0], v)
    b = profile_at(PROFILES[j0 + 1], v)
    if a is None or b is None:
        return None
    return Vector((H.lerp(a[0], b[0], t), H.lerp(a[1], b[1], t), z))


def foot_v(z):
    """The lowest v the wall table reaches at z (the foot)."""
    fj = (z - FACE_Z0) / FACE_DZ
    j0 = max(0, min(NCOL - 2, int(math.floor(fj))))
    return max(PROFILES[j0][0][0], PROFILES[j0 + 1][0][0])


# The foot as one smooth line. The table's foot steps two units at a time from column to column, and ice that ended on
# those steps came to points (it read as a hem). The highest foot within FOOT_REACH either side, then averaged over the
# same reach: a ramp, never below the rock's own foot (every point averaged is a maximum over a window that holds z).
FOOT_REACH = 3.0


def _foot_dilated(z):
    return max(foot_v(z + FOOT_REACH * k / 6.0) for k in range(-6, 7))


def foot_line(z):
    return sum(_foot_dilated(z + FOOT_REACH * k / 6.0) for k in range(-6, 7)) / 13.0


def wall_normal(z, v, h=1.2):
    """The rock's outward normal (into the gorge, or up on the top), from a wide difference so the ice's offset follows
    the wall's shape and not the table's steps."""
    p = wall(z, v)
    pz1, pz0 = wall(z + h, v) or p, wall(z - h, v) or p
    pv1, pv0 = wall(z, v + h) or p, wall(z, v - h) or p
    n = (pz1 - pz0).cross(pv1 - pv0)
    if n.length < 1e-9:
        return Vector((-1.0, 0.0, 0.0))
    return n.normalized()


def soft(t):
    return H.smoothstep(0.0, 1.0, t)


class Seep:
    """The seep's thickness over the wall (scene units out of the rock), from the seed."""

    def __init__(self, seed, ledges):
        rng = random.Random(seed)
        noise = lambda: H.value_noise_1d(rng.randrange(1 << 30))  # noqa: E731
        self.centre_n, self.left_n, self.right_n = noise(), noise(), noise()
        self.foot_n = noise()
        self.ribs = []
        count = 13
        for k in range(count):
            p = -0.88 + 1.76 * (k + rng.uniform(0.3, 0.7)) / count
            edge = abs(p)
            self.ribs.append({
                "p": p, "w": rng.uniform(0.6, 1.05) * (1.0 - 0.2 * edge), "a": rng.uniform(0.3, 0.6) * (1.0 - 0.3 * edge),
                # the ribs near the edges start lower (fed where the curtain has spread) and some end above the foot
                "top": RIM_V + 0.5 - edge * rng.uniform(4.0, 12.0),
                "bottom": rng.uniform(25.0, 27.0) if rng.random() < 0.7 else rng.uniform(30.0, 38.0),
                "wander": noise(), "bead": noise(), "wide": noise(), "phase": rng.uniform(0, 100)})
        self.ledges = []
        for i, y in enumerate(LEDGES[:max(0, ledges)]):
            self.ledges.append({
                "y": y, "b": (1.0, 1.25, 0.95)[i] * rng.uniform(0.9, 1.1), "q": rng.uniform(-0.25, 0.25),
                "s": rng.uniform(0.55, 0.8), "lip": noise(), "phase": rng.uniform(0, 100)})
        # two thin runners that came over the rim beside the notch: (z, top v, bottom v, half width, height)
        self.runners = [
            {"z": NOTCH_Z - 9.5, "top": RIM_V - 0.2, "bottom": 45.0, "w": 0.55, "a": 0.28, "wander": noise()},
            {"z": NOTCH_Z + 9.0, "top": RIM_V - 0.4, "bottom": 51.5, "w": 0.45, "a": 0.24, "wander": noise()},
        ]

    # ---- the curtain's outline ---------------------------------------------------------------------------------------
    @staticmethod
    def drop(v):
        """0 at the rim, 1 at the foot."""
        return max(0.0, min(1.0, (RIM_V - v) / (RIM_V - 27.0)))

    def centre(self, v):
        return NOTCH_Z + 1.3 * self.centre_n((RIM_V - v) / 8.0) - 0.8 * self.drop(v)

    def half_widths(self, v):
        d = self.drop(v)
        hw = 5.0 + 9.5 * d ** 0.85
        if v > RIM_V:   # over the top it narrows back to the notch
            hw = 5.0 - 2.0 * min(1.0, (v - RIM_V) / 2.0)
        left = hw * (1.0 + 0.2 * self.left_n(v / 3.5) * d)      # toward -z (the camera's side)
        right = hw * (1.0 + 0.2 * self.right_n(v / 3.5) * d)
        return left, right

    def bottom(self, z):
        """Where the glaze ends at z: above the smooth foot, in rounded tongues (lower where a rib carried more water)."""
        lobe = 0.5 + 0.5 * self.foot_n(z / 2.2)
        tongue = 0.0
        for r in self.ribs:
            if r["bottom"] > 28.0:
                continue
            rc = self.centre(foot_line(z) + 1.0) + 0.5 * sum(self.half_widths(foot_line(z) + 1.0)) * r["p"]
            tongue = max(tongue, math.exp(-((z - rc) / (1.4 * r["w"])) ** 2))
        return foot_line(z) + 0.35 + 1.3 * (1.0 - tongue) * (0.6 + 0.4 * lobe)

    def lip(self, ledge, z):
        """The height of a ledge's lip at z: scalloped, sagging a little where ribs run over it."""
        return ledge["y"] + 0.75 * ledge["lip"]((z + ledge["phase"]) / 2.6)

    # ---- thickness -----------------------------------------------------------------------------------------------------
    def parts(self, z, v):
        """(total, rib share, ledge share, the nearest ledge's lip distance below v (or None)) at (z, v)."""
        c = self.centre(v)
        left, right = self.half_widths(v)
        u = (z - c) / (left if z < c else right)
        d = self.drop(v)
        env = 1.0 - H.smoothstep(0.72, 1.0, abs(u))
        foot = self.bottom(z)
        # the glaze: a film a few centimetres thick, a little fuller as it falls, a low apron where it pooled at the foot
        th = 0.22 + 0.3 * d + 0.7 * math.exp(-((v - (foot + 1.8)) / 1.8) ** 2)
        if v > RIM_V:   # over the rim only a thin rounded lip: the ice that froze where the melt spilled over
            th = 0.3 * (1.0 - H.smoothstep(RIM_V + 0.2, RIM_V + 2.0, v))
        dome = th * max(0.0, 1.0 - u * u) ** 0.35
        ribs = 0.0
        hw = 0.5 * (left + right)
        rib_fade = 1.0 - H.smoothstep(RIM_V - 2.5, RIM_V + 0.3, v)
        for r in self.ribs:
            if v > r["top"] + 1.5 or v < r["bottom"] - 1.5:
                continue
            along = H.smoothstep(r["bottom"] - 1.5, r["bottom"] + 1.0, v) * (1.0 - H.smoothstep(r["top"] - 1.0, r["top"] + 1.5, v))
            rc = c + hw * r["p"] + 0.9 * r["wander"]((v + r["phase"]) / 4.0)
            w = r["w"] * (0.85 + 0.3 * r["wide"]((v + r["phase"]) / 3.0))
            dz = (z - rc) / w
            if abs(dz) >= 1.0:
                continue
            a = r["a"] * (0.8 + 0.32 * r["bead"]((v + r["phase"]) / 1.9)) * (0.6 + 0.5 * d)
            ribs += a * along * rib_fade * math.sqrt(1.0 - dz * dz)
        ledge_sum, below = 0.0, None
        for lg in self.ledges:
            y = self.lip(lg, z)
            x = v - y
            if x >= 0:
                prof = math.exp(-(x / 2.0) ** 2)
            else:
                prof = math.exp(-(x / 0.38) ** 2)
            lc = c + hw * lg["q"]
            win = 1.0 - H.smoothstep(0.55, 1.0, abs(z - lc) / (hw * lg["s"]))
            ledge_sum += lg["b"] * prof * win
            if x < 0 and win > 0.3 and (below is None or -x < below):
                below = -x
        body = dome + ribs + ledge_sum
        # the foot and the rim's far edge taper into the rock
        body *= H.smoothstep(foot + 0.1, foot + 1.4, v)
        runners = 0.0
        for rn in self.runners:
            if v > rn["top"] + 0.5 or v < rn["bottom"] - 1.0:
                continue
            along = H.smoothstep(rn["bottom"] - 1.0, rn["bottom"] + 2.5, v) * (1.0 - H.smoothstep(rn["top"] - 0.3, rn["top"] + 0.5, v))
            rz = rn["z"] + 0.8 * rn["wander"](v / 3.0)
            dz = (z - rz) / rn["w"]
            if abs(dz) < 1.0:
                runners += rn["a"] * along * math.sqrt(1.0 - dz * dz)
        total = env * body + runners
        rib_share = (env * ribs + runners) / total if total > 1e-6 else 0.0
        ledge_share = env * ledge_sum / total if total > 1e-6 else 0.0
        return total, rib_share, ledge_share, below

    def offset(self, raw):
        """Thickness as built: the raw thickness plus a film edge, diving into the rock where there is no ice."""
        k = H.smoothstep(0.0, 0.12, raw)
        return raw + EDGE * k - SINK * (1.0 - k)


def v_rows(ledges):
    """The surface's rows in v: 0.6 apart, closer at each ledge's lip, at the foot and over the rim."""
    rows = []
    v = 24.0
    while v <= RIM_V + 5.0:
        step = 0.6
        if any(y - 1.8 <= v <= y + 1.4 for y in LEDGES[:ledges]):
            step = 0.22
        elif v >= RIM_V - 1.2:
            step = 0.3
        rows.append(v)
        v += step
    return rows


def build_sheet(bm, seep, info, ledges):
    zs = []
    z = -539.0
    while z <= -502.0:
        zs.append(z)
        z += 0.4
    vs = v_rows(ledges)
    grid = {}
    raw = {}
    for i, z in enumerate(zs):
        for k, v in enumerate(vs):
            p = wall(z, v)
            if p is None:
                continue
            total, rib, led, below = seep.parts(z, v)
            raw[i, k] = (total, rib, led, below, p, v)
    # no specks: a few cells the tongues' noise leaves apart from the sheet read as a stray chip on the floor. Parts are
    # joined through cells that stand out of the rock (offset > 0): ice too thin to show is sunk, so a patch joined to
    # the sheet only through it still reads as a speck. Parts of SPECK cells or more stay (the sheet, the runners).
    ice = {q for q, r in raw.items() if r[0] > 0.0 and seep.offset(r[0]) > 0.0}
    body, seen = set(), set()
    for start in ice:
        if start in seen:
            continue
        part, todo = set(), [start]
        seen.add(start)
        while todo:
            i, k = todo.pop()
            part.add((i, k))
            for q in ((i - 1, k), (i + 1, k), (i, k - 1), (i, k + 1)):
                if q in ice and q not in seen:
                    seen.add(q)
                    todo.append(q)
        if len(part) >= SPECK:
            body |= part
    # every other cell with ice goes, the thin sunk ones round a speck too; the parts' own sunk rim is the ring of
    # cells beside them, which keep their ice
    rim = {(i + di, k + dk) for (i, k) in body for di in (-1, 0, 1) for dk in (-1, 0, 1)}
    for q, r in raw.items():
        if r[0] > 0.0 and q not in rim:
            raw[q] = (0.0,) + r[1:]
    # keep the vertices that touch any ice (a ring of sunk ones closes the edge)
    keep = set()
    for (i, k), r in raw.items():
        if r[0] > 0.0:
            for di in (-1, 0, 1):
                for dk in (-1, 0, 1):
                    if (i + di, k + dk) in raw:
                        keep.add((i + di, k + dk))
    for (i, k) in keep:
        total, rib, led, below, p, v = raw[i, k]
        n = wall_normal(zs[i], v)
        s = p + n * seep.offset(total)
        vert = bm.verts.new(H.scene_to_blender(ORIGIN, s))
        grid[i, k] = vert
        info[vert] = ("sheet", total, rib, led, below, i, k)
    out = {}
    faces = []
    for (i, k), a in grid.items():
        b, c, d = grid.get((i + 1, k)), grid.get((i + 1, k + 1)), grid.get((i, k + 1))
        if b is None or c is None or d is None:
            continue
        if max(raw[q][0] for q in ((i, k), (i + 1, k), (i + 1, k + 1), (i, k + 1))) <= 0.0:
            continue
        f = bm.faces.new((a, b, c, d))
        faces.append((f, zs[i] + 0.2, vs[k]))
    # every face toward the gorge (or up, over the top): the rock's outward normal, in Blender's axes
    for f, z, v in faces:
        f.normal_update()
        n = wall_normal(z, v)
        if f.normal.dot(Vector((n.x, n.z, n.y))) < 0:
            f.normal_flip()
    out["laplacian"] = {}
    for (i, k) in grid:
        t = raw[i, k][0]
        nb = [raw[q][0] for q in ((i - 1, k), (i + 1, k), (i, k - 1), (i, k + 1)) if q in raw]
        out["laplacian"][i, k] = (sum(nb) / len(nb) - t) if nb else 0.0
    return out, zs, vs


def place_candles(bm, seep, info, rng):
    """Short candles of ice under each ledge's lip: most short, a few long, every one clear of the next ledge down."""
    count = 0
    lows = [lg["y"] for lg in seep.ledges[1:]] + [None]
    for lg, low in zip(seep.ledges, lows):
        c = seep.centre(lg["y"])
        left, right = seep.half_widths(lg["y"])
        hw = 0.5 * (left + right)
        lc = c + hw * lg["q"]
        span = hw * lg["s"] * 0.85
        n_want = int(round(2 * span / 10.0 * 4.5))
        placed = []
        tries = 0
        while len(placed) < n_want and tries < n_want * 40:
            tries += 1
            z = lc + rng.uniform(-span, span)
            y = seep.lip(lg, z)
            total, _, led, _ = seep.parts(z, y + 0.15)
            if led < 0.35:
                continue
            centre_w = 1.0 - H.smoothstep(0.0, 1.0, abs(z - lc) / span)
            L = 0.8 + (3.6 * (0.45 + 0.55 * centre_w) - 0.8) * rng.random() ** 2.4
            floor_v = (low + 1.2) if low is not None else seep.bottom(z) + 1.8
            L = min(L, y - 0.3 - floor_v)
            if L < 0.6:
                continue
            R = 0.06 * L ** 0.75 + 0.11
            if any(abs(pz - z) < (pr + R) * 1.15 for pz, pr in placed):
                continue
            placed.append((z, R))
            p = wall(z, y - 0.2)
            if p is None:
                continue
            n = wall_normal(z, y - 0.2)
            stand = max(R + 0.12, seep.offset(total) - R - 0.15)
            root = p + n * stand
            sides = 6 if R > 0.32 else 5
            lean = (rng.gauss(0, 0.02), rng.gauss(0, 0.02))
            H.icicle(bm, info, rng, H.scene_to_blender(ORIGIN, root), L / H.UNITS_PER_METRE, R / H.UNITS_PER_METRE,
                     sides, lean, lift=0.05 + R / H.UNITS_PER_METRE * 0.5)
            count += 1
    return count


def colour_for(info, lap):
    kind = info[0]
    if kind == "icicle":
        return H.icicle_colour(info)
    if kind == "sheet":
        _, total, rib, led, below, i, k = info
        # thin: rib crests and the film at the edge hold the texture's own light; the thick apron and ledges go deep
        crest = H.smoothstep(0.15, 0.6, rib)
        film = 1.0 - H.smoothstep(0.2, 0.8, total)
        thick = H.smoothstep(0.9, 1.8, total)
        thin = H.clamp01(0.55 + 0.25 * crest + 0.2 * film - 0.3 * thick)
        # open: shut in along the grooves between ribs and in the shade under a ledge's lip
        groove = H.clamp01(lap.get((i, k), 0.0) / 0.15)
        under = 0.0 if below is None else (1.0 - H.smoothstep(0.3, 2.2, below))
        open_ = H.clamp01(0.9 - 0.4 * groove - 0.3 * under)
        # a little held light along each ledge's rounded lip
        glow = 0.12 * H.smoothstep(0.35, 0.8, led) * (1.0 - H.smoothstep(0.0, 0.5, below or 0.0))
        return (thin, open_, glow)
    return (0.3, 0.6, 0.0)


def build(seed, ledges):
    H.clear_scene()
    rng = random.Random(seed * 7919 + 1)
    seep = Seep(seed, ledges)
    bm = bmesh.new()
    info = {}
    extra, _, _ = build_sheet(bm, seep, info, ledges)
    before = set(bm.faces)
    count = place_candles(bm, seep, info, rng)
    candle_faces = [f for f in bm.faces if f not in before]
    if candle_faces:
        bmesh.ops.recalc_face_normals(bm, faces=candle_faces)
    bm.verts.index_update()
    keyed = {v.index: info.get(v, ("inside",)) for v in bm.verts}
    me = __import__("bpy").data.meshes.new(NAME)
    bm.to_mesh(me)
    bm.free()
    order = iter(range(len(me.vertices)))
    lap = extra["laplacian"]

    def colour_of(co, n, _it=order):
        return colour_for(keyed[next(_it)], lap)

    piece = H.Piece(NAME)
    piece.add_mesh(me, colour_of)
    return piece, count, me


def preview(me, path, eye, target, fov):
    """A quick Cycles look from the game camera, over a stand-in for the wall built from FACE/RIM/TOP."""
    bm = bmesh.new()
    zs = [FACE_Z0 + FACE_DZ * j for j in range(NCOL)]
    vs = [FACE_Y0 + FACE_DY * i for i in range(len(FACE_X))] + [60.5, RIM_V, RIM_V + 1.5, RIM_V + 6.0]
    verts = {}
    for i, z in enumerate(zs):
        for k, v in enumerate(vs):
            p = wall(z, v)
            if p is not None:
                verts[i, k] = bm.verts.new(H.scene_to_blender(ORIGIN, p))
    for (i, k), a in verts.items():
        b, c, d = verts.get((i + 1, k)), verts.get((i + 1, k + 1)), verts.get((i, k + 1))
        if b and c and d:
            bm.faces.new((a, b, c, d))
    H.render_preview(me, bm, ORIGIN, eye, target, fov, path)


def main():
    a = H.args({"out": "", "seed": 3, "ledges": 3, "name": NAME, "preview": "", "eye": "36.7,53.1,-633.3",
                "target": "25.5,41.8,-534.5", "fov": 31.7})
    if not a["out"]:
        raise SystemExit("--out DIR is required")
    piece, count, me = build(a["seed"], a["ledges"])
    path = os.path.join(a["out"], a["name"] + ".txt")
    H.write_mesh(piece, path, ["lane B550 wall_seep.py, seed %d: %d ledges, %d candles on maca03's right-hand wall"
                               % (a["seed"], min(a["ledges"], len(LEDGES)), count),
                               "origin (maca03 scene units): %g %g %g" % ORIGIN])
    H.report(piece, path)
    if a["preview"]:
        eye = tuple(float(v) for v in a["eye"].split(","))
        target = tuple(float(v) for v in a["target"].split(","))
        preview(me, a["preview"], eye, target, a["fov"])


main()
