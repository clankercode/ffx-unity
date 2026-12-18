"""FFXU lane B550: maca05's icicle fringe under the right-hand rock lip (Blender 5, headless).

    blender -b --factory-startup -P tools/blender/macalania/icicle_fringe.py -- --out DIR [--seed N]
        [--glaze on|off] [--name NAME] [--preview PNG --eye " x,y,z" --target " x,y,z" --fov DEG]

(a leading space keeps a negative coordinate list from being read as a flag)

Writes DIR/maca05-lip-icicles.txt (FloraHeroes' text mesh). The piece's origin is ORIGIN in maca05's scene units, so
its placement line is `maca05 lip-icicles maca05-lip-icicles <ORIGIN> 0 0 0 1 ice ...`.

What it is: the rock lip over the frozen ride is the one overhang in the room that a cold wind would hang with ice.
Water that crept over the lip gathered at its low points and ran down into icicles: a few curtains (the longest in
the middle of each, the many short ones round it), gaps where the lip turns up, nothing on the stretch above the
rider's head. Each icicle grows out of a low skin of ice frozen onto the rock's lower face; the skins of neighbours
run together into one scalloped fringe, so the curtain reads as grown on the rock and not stuck on. (A continuous
band along the lip was tried first and read as a slot cut into the rock.)

No game data is read: LIP holds the few numbers measured once from the room (where the lip's nose runs, how its lower
face falls away behind the nose, and the lowest a tip may hang so the ride keeps its headroom). Everything else comes
from the seed.
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import heromesh as H  # noqa: E402

import bmesh  # noqa: E402
from mathutils import Vector  # noqa: E402

NAME = "maca05-lip-icicles"

# maca05 scene units (Unity world: x, y up, z toward the rock face), every 4 units along the lip:
# x, the lip's most forward z, the nose's height there, the height of the rock's lower face 0.5/1/2/3 units behind
# the front, and the lowest an icicle tip may hang (36 units over the ride within 40 units of it).
LIP = [
    (-596, 253.3, 54, 53.1, 52.5, 51.3, 50.4, 36.5), (-600, 253.3, 54.5, 53.1, 52.5, 51.4, 50.3, 36.5),
    (-604, 253.8, 56, 53, 52.4, 51.3, 50.2, 36.5), (-608, 254.1, 56, 53.1, 52.5, 51.4, 50.3, 36.2),
    (-612, 255, 59, 53.5, 52.8, 51.9, 50.9, 36.2), (-616, 256.3, 59.5, 54.9, 53.3, 52.3, 51.4, 36.2),
    (-620, 258.2, 56.5, 54.2, 53.3, 52.4, 51.2, 36.2), (-624, 260.5, 56, 53.5, 52.9, 51.6, 49.7, 36.2),
    (-628, 262.7, 54.5, 53.3, 52.4, 50, 48.1, 35.6), (-632, 264.1, 54, 52.7, 51.5, 49.1, 46.8, 35.6),
    (-636, 264.8, 54, 52.7, 51.6, 49.1, 46.8, 35.6), (-640, 265.4, 54, 52.8, 51.6, 49.2, 46.9, 35.6),
    (-644, 266, 54.5, 52.8, 51.6, 49.2, 47, 35.6), (-648, 266.6, 54.5, 52.7, 51.5, 49.3, 47, 35.6),
    (-652, 266.5, 54.5, 52.7, 51.5, 49.3, 47, 35.6), (-656, 265.9, 54.5, 52.8, 51.6, 49.2, 46.9, 35.6),
    (-660, 265.3, 54, 52.8, 51.6, 49.1, 46.8, 35.6), (-664, 264.7, 54, 52.7, 51.5, 49, 46.7, 35.6),
    (-668, 264.1, 54, 52.6, 51.3, 48.8, 46.6, 35.6), (-672, 262.4, 54, 53.3, 52.4, 50.7, 48.4, 35.6),
    (-676, 260.1, 56.5, 53.3, 53, 51.8, 50.6, 36.2), (-680, 257.6, 56, 53.9, 53.1, 52.4, 51.6, 36.2),
    (-684, 256, 58, 53.5, 52.8, 52, 51.2, 36.2), (-688, 254.8, 56.5, 53, 52.4, 51.3, 50.5, 36.2),
    (-692, 254, 56, 53, 52.3, 51, 50, 36.5), (-696, 253.6, 55, 53, 52.2, 50.8, 49.9, 36.5),
    (-700, 253.2, 54.5, 52.9, 52.1, 50.8, 50, 36.5), (-704, 254.4, 56.5, 52.9, 52, 50.8, 49.7, 36.5),
    (-708, 255.7, 56.5, 53.1, 52, 50.7, 49.7, 36.4), (-712, 257.4, 56.5, 53.5, 52.3, 50.9, 50, 36.4),
    (-716, 259.8, 57, 54.7, 51.9, 50.9, 49.9, 36.4), (-720, 261.6, 57, 51.9, 51.4, 50.3, 49.2, 36.4),
    (-724, 262.3, 56.5, 51.9, 51.3, 50.2, 49.4, 36.4), (-728, 263, 55.5, 51.9, 51.3, 50.3, 49.6, 36.4),
    (-732, 263.8, 55, 52, 51.3, 50.6, 49.8, 32.3), (-736, 265.4, 54.5, 52.7, 51.3, 50.6, 49.6, 32.3),
    (-740, 267.6, 54, 51.4, 50.9, 50.1, 49.3, 31.9), (-744, 270.3, 54, 51.3, 50.7, 49.8, 49, 31.7),
    (-748, 273.1, 53.5, 51.2, 50.6, 49.5, 48.7, 31.6), (-752, 275.9, 53, 51, 50.5, 49.3, 48.3, 31.5),
    (-756, 278.6, 52.5, 50.9, 50.4, 49.2, 47.5, 31.4), (-760, 280.6, 51.5, 50.7, 50, 48.7, 45.5, 31),
]
DEPTHS = (0.0, 0.5, 1.0, 2.0, 3.0)
ORIGIN = (-670.0, 50.0, 264.0)

# The curtains (scene units): centre x, half width, strength 0..1, the longest icicle in it, icicles a metre.
# The near curtain hangs into the frame's top right; the main one fills the deepest overhang; a short one ties
# them to the far end. Nothing over the rider's head (x -690..-735 is in front of the hero's head in the game shot).
CURTAINS = [
    (-606.0, 12.0, 0.95, 15.0, 8.0),
    (-648.0, 20.0, 1.00, 16.0, 9.0),
    (-681.0, 6.5, 0.70, 10.0, 6.0),
    (-748.0, 9.0, 0.50, 6.0, 4.5),
]


def lip_row(x):
    """The LIP row at x, linearly interpolated (clamped at the ends)."""
    xs = [r[0] for r in LIP]
    if x >= xs[0]:
        return LIP[0]
    if x <= xs[-1]:
        return LIP[-1]
    for a, b in zip(LIP, LIP[1:]):
        if a[0] >= x >= b[0]:
            t = (a[0] - x) / (a[0] - b[0])
            return tuple(H.lerp(p, q, t) for p, q in zip(a, b))
    return LIP[-1]


def rock_profile(row):
    """The rock's lower face at this x as (d, y) nodes, d behind the lip's front: the nose, then 0.5/1/2/3 behind."""
    _, _, yb, h05, h1, h2, h3, _ = row
    return [(0.0, yb), (0.5, h05), (1.0, h1), (2.0, h2), (3.0, h3)]


def profile_at(nodes, d):
    """The lower face's height d behind the front, and its outward normal (toward the open air: forward and down)."""
    d = max(0.0, min(3.0, d))
    for (d0, y0), (d1, y1) in zip(nodes, nodes[1:]):
        if d0 <= d <= d1:
            t = (d - d0) / (d1 - d0) if d1 > d0 else 0.0
            y = H.lerp(y0, y1, t)
            td, ty = d1 - d0, y1 - y0
            ln = math.hypot(td, ty) or 1.0
            return y, (ty / ln, -td / ln)   # (d, y) components of the outward normal
    return nodes[-1][1], (-1.0, 0.0)


def scene_point(x, zf, d, y):
    return (x, y, zf + d)


class Envelope:
    def __init__(self, seed):
        self.seed = seed

    def curtain(self, x):
        best = (0.0, None)
        for c in CURTAINS:
            cx, hw, strength = c[0], c[1], c[2]
            t = abs(x - cx) / hw
            v = strength * (1.0 - H.smoothstep(0.45, 1.0, t))
            if v > best[0]:
                best = (v, c)
        return best



def bead(bm, colours, rng, centre, nrm_d, nrm_y, R, sink):
    """The ice gathered round one icicle's root: a squashed, half-buried lump stretched along the lip, so a curtain's
    roots overlap into one scalloped fringe (never a straight band: a band reads as a slot cut in the rock).
    centre: the root (Blender metres); (nrm_d, nrm_y): the rock's lower face's outward normal in the lip's profile."""
    res = bmesh.ops.create_uvsphere(bm, u_segments=8, v_segments=5, radius=1.0)
    verts = res["verts"]
    ax = R * rng.uniform(2.2, 3.0)          # along the lip: long, so neighbours run together into one scallop
    an = R * rng.uniform(0.22, 0.3)         # out of the rock face: a glaze, never a knob
    at = R * rng.uniform(1.6, 2.2)          # up the face, back under the overhang
    # the lip's profile frame in Blender axes: the face's outward normal and its tangent (scene d is Blender +y)
    n = Vector((0.0, nrm_d, nrm_y)).normalized()
    t = Vector((0.0, nrm_y, -nrm_d)).normalized()
    if t.z < 0:
        t = -t
    xa = Vector((1.0, 0.0, 0.0))
    yaw = rng.uniform(-0.25, 0.25)
    xa = Vector((math.cos(yaw), math.sin(yaw) * 0.3, 0.0)).normalized()
    # the glaze lies on the face above and behind the root (the icicle drops from its lower edge), mostly sunk
    c = centre - n * sink + t * (at * 0.55)
    for v in verts:
        p = v.co.copy()
        # flatter on the rock side, a low swell on the outer side that thins to nothing at its ends along the lip
        # (ice that ran and froze, not a lump set on the rock)
        out = p.z
        k = an * (1.0 if out > 0 else 0.55) * (1.0 - 0.6 * abs(p.x) ** 1.5)
        v.co = c + xa * (p.x * ax) + t * (p.y * at) + n * (out * k)
        colours[v] = ("bead", out, R)
    return verts


def icicle(bm, colours, rng, root, length, radius, sides, lean, lift):
    """One icicle hanging from root (Blender metres): a slightly elliptic, twisting cone with a flared root, frozen drip
    rings, a gentle kink and a rounded point. lift: how much of the root ring is buried in its root's ice skin (metres)."""
    L, R = length, radius
    rings = max(5, min(16, int(round(L / 0.11)) + 4))
    ell = rng.uniform(0.0, 0.2)
    rot0 = rng.uniform(0, math.pi)
    twist = rng.uniform(-0.6, 0.6)
    ripple = rng.uniform(0.04, 0.11)
    freq = max(1.0, L / rng.uniform(0.18, 0.32))
    phase = rng.uniform(0, 2 * math.pi)
    kink_t = rng.uniform(0.3, 0.8)
    kink = Vector((rng.gauss(0, 1), rng.gauss(0, 1), 0)) * (0.012 * L)
    lean_v = Vector((lean[0], lean[1], 0))
    prev = None
    ring_verts = []
    for i in range(rings + 1):
        t = (i / rings) ** 1.12
        centre = root + Vector((0, 0, lift - t * (L + lift)))
        centre += lean_v * (t * t * L) + kink * H.smoothstep(kink_t - 0.15, kink_t + 0.15, t)
        r = R * (1.0 - t) ** 0.88 * (1.0 + 0.22 * math.exp(-(t / 0.07) ** 2))
        r *= 1.0 + ripple * math.sin(2 * math.pi * freq * t + phase) * (1.0 - t) ** 0.6
        if i == rings:
            break
        a0 = rot0 + twist * t
        ring = []
        for s in range(sides):
            a = a0 + 2 * math.pi * s / sides
            v = bm.verts.new(centre + Vector((math.cos(a) * r * (1 + ell), math.sin(a) * r * (1 - ell), 0)))
            colours[v] = ("icicle", t, L, R)
            ring.append(v)
        ring_verts.append(ring)
        prev = centre
    tip_centre = root + Vector((0, 0, -L)) + lean_v * L + kink
    tip = bm.verts.new(tip_centre + Vector((0, 0, -0.012)))
    colours[tip] = ("icicle", 1.0, L, R)
    for a, b in zip(ring_verts, ring_verts[1:]):
        for s in range(sides):
            s2 = (s + 1) % sides
            bm.faces.new((a[s], a[s2], b[s2], b[s]))
    last = ring_verts[-1]
    for s in range(sides):
        bm.faces.new((last[s], last[(s + 1) % sides], tip))
    top = ring_verts[0]
    cap = bm.verts.new(root + Vector((0, 0, lift + 0.01)))
    colours[cap] = ("icicle", 0.0, L, R)
    for s in range(sides):
        bm.faces.new((top[(s + 1) % sides], top[s], cap))
    return prev


def place_icicles(bm, env, colours, rng):
    """The curtains' icicles: spaced along the lip (never two roots closer than their radii allow), the longest near
    each curtain's middle, the many short round it, every tip above the ride's headroom."""
    placed = []
    roots = []
    count = 0
    for cx, hw, strength, longest, per_metre in CURTAINS:
        n = int(round(2 * hw / H.UNITS_PER_METRE * per_metre * strength))
        tries = 0
        made = 0
        while made < n and tries < n * 40:
            tries += 1
            x = cx + rng.uniform(-hw, hw) * (0.35 + 0.65 * rng.random())
            v, _ = env.curtain(x)
            if v < 0.18 or rng.random() > v:
                continue
            row = lip_row(x)
            nodes = rock_profile(row)
            zf = row[1]
            d = rng.uniform(0.45, 1.5)
            y, nrm = profile_at(nodes, d)
            # the root sits just off the rock's lower face (its bead swells round it)
            off = 0.06
            ry = y + nrm[1] * off
            rd = d + nrm[0] * off
            # length: long in the curtain's middle, a long tail of short ones; never below the ride's headroom
            centre_w = 1.0 - H.smoothstep(0.0, 1.0, abs(x - cx) / hw)
            u = rng.random()
            L = 1.2 + (longest * (0.35 + 0.65 * centre_w) - 1.2) * u ** 2.6
            L = min(L, ry - row[7] - 0.4)
            if L < 0.8:
                continue
            R = 0.1 * L ** 0.72 + 0.16
            clash = False
            for px, pd, pr in placed:
                if math.hypot(px - x, pd - rd) < (pr + R) * 1.05:
                    clash = True
                    break
            if clash:
                continue
            placed.append((x, rd, R))
            root = H.scene_to_blender(ORIGIN, scene_point(x, zf, rd, ry))
            roots.append((root, nrm, R / H.UNITS_PER_METRE))
            sides = 7 if R > 0.75 else 6 if R > 0.45 else 5
            lean = (rng.gauss(0, 0.025), rng.gauss(0, 0.025))
            icicle(bm, colours, rng, root, L / H.UNITS_PER_METRE, R / H.UNITS_PER_METRE, sides, lean,
                   lift=0.03 + R / H.UNITS_PER_METRE * 0.4)
            made += 1
            count += 1
    return count, roots


def colour_for(info):
    kind = info[0]
    if kind == "icicle":
        _, t, L, R = info
        thin = H.clamp01(0.22 + 0.78 * H.smoothstep(0.08, 0.92, t) + (0.6 - min(R, 0.6)) * 0.25)
        open_ = 0.5 + 0.5 * H.smoothstep(0.0, 0.35, t)
        glow = 0.3 * H.smoothstep(0.7, 1.0, t) * H.smoothstep(4.0, 12.0, L)
        return (thin, open_, glow)
    if kind == "bead":
        _, out, R = info
        # thin glassy ice on the outer skin, a little deeper where it meets the rock; open to the light below
        thin = H.clamp01(0.45 + 0.3 * H.smoothstep(-0.2, 1.0, out))
        open_ = 0.6 + 0.35 * H.smoothstep(-0.5, 0.8, out)
        return (thin, open_, 0.0)
    return (0.0, 0.3, 0.0)


def build(seed, glaze=True):
    H.clear_scene()
    rng = random.Random(seed)
    env = Envelope(seed)
    bm = bmesh.new()
    info = {}
    count, roots = place_icicles(bm, env, info, rng)
    if glaze:
        for root, nrm, R in roots:
            bead(bm, info, rng, root, nrm[0], nrm[1], R, sink=R * 0.12)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    piece = H.Piece(NAME)
    keyed = {}
    bm.verts.index_update()
    for v in bm.verts:
        keyed[v.index] = info.get(v, ("inside", 0.0, 0.0, 0.0))
    me = __import__("bpy").data.meshes.new(NAME)
    bm.to_mesh(me)
    bm.free()
    by_index = keyed
    order = iter(range(len(me.vertices)))

    def colour_of(co, n, _it=order):
        return colour_for(by_index[next(_it)])

    piece.add_mesh(me, colour_of)
    return piece, count, me


def preview(me, path, eye, target, fov):
    import bpy
    ob = H.link(bpy.data.objects.new(NAME, me))
    for p in me.polygons:
        p.use_smooth = True
    mat = bpy.data.materials.new("ice")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.55, 0.68, 0.85, 1)
    bsdf.inputs["Roughness"].default_value = 0.35
    me.materials.append(mat)
    # a stand-in for the rock (from LIP's own numbers): a dark slab along the nose and its lower face
    bm = bmesh.new()
    rows = []
    for row in LIP:
        x, zf = row[0], row[1]
        pts = [(x, row[2] + 6, zf + 4), (x, row[2], zf), (x, row[3], zf + 0.5), (x, row[4], zf + 1),
               (x, row[5], zf + 2), (x, row[6], zf + 3), (x, row[6] - 25, zf + 9)]
        rows.append([bm.verts.new(H.scene_to_blender(ORIGIN, p)) for p in pts])
    for a, b in zip(rows, rows[1:]):
        for k in range(len(a) - 1):
            bm.faces.new((a[k], a[k + 1], b[k + 1], b[k]))
    rock_me = bpy.data.meshes.new("rock")
    bm.to_mesh(rock_me)
    bm.free()
    rock = H.link(bpy.data.objects.new("rock", rock_me))
    rmat = bpy.data.materials.new("rock")
    rmat.use_nodes = True
    rmat.node_tree.nodes.get("Principled BSDF").inputs["Base Color"].default_value = (0.08, 0.1, 0.14, 1)
    rock_me.materials.append(rmat)
    cam_data = bpy.data.cameras.new("cam")
    cam_data.sensor_fit = "VERTICAL"
    cam_data.angle_y = math.radians(fov)
    cam = H.link(bpy.data.objects.new("cam", cam_data))
    e = H.scene_to_blender(ORIGIN, eye)
    t = H.scene_to_blender(ORIGIN, target)
    cam.location = e
    cam.rotation_mode = "QUATERNION"
    cam.rotation_quaternion = (t - e).to_track_quat("-Z", "Y")
    scn = bpy.context.scene
    scn.camera = cam
    sun = H.link(bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN")))
    sun.data.energy = 2.5
    sun.rotation_euler = (math.radians(40), 0, math.radians(-30))
    scn.world = bpy.data.worlds.new("w")
    scn.world.use_nodes = True
    scn.world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.35, 0.42, 0.55, 1)
    scn.render.engine = "CYCLES"
    scn.cycles.device = "CPU"
    scn.cycles.samples = 24
    scn.cycles.use_denoising = False
    scn.render.resolution_x, scn.render.resolution_y = 1861, 1024
    scn.render.resolution_percentage = 50
    scn.render.filepath = path
    bpy.ops.render.render(write_still=True)


def main():
    a = H.args({"out": "", "seed": 5, "glaze": True, "name": NAME, "preview": "", "eye": "-534.9,7.0,160.4",
                "target": "-624.4,16.1,203.9", "fov": 33.4})
    if not a["out"]:
        raise SystemExit("--out DIR is required")
    piece, count, me = build(a["seed"], a["glaze"])
    path = os.path.join(a["out"], a["name"] + ".txt")
    H.write_mesh(piece, path, ["lane B550 icicle_fringe.py, seed %d%s: %d icicles in %d curtains under maca05's lip"
                               % (a["seed"], "" if a["glaze"] else ", no root glaze", count, len(CURTAINS)),
                               "origin (maca05 scene units): %g %g %g" % ORIGIN])
    H.report(piece, path)
    if a["preview"]:
        eye = tuple(float(v) for v in a["eye"].split(","))
        target = tuple(float(v) for v in a["target"].split(","))
        preview(me, a["preview"], eye, target, a["fov"])


main()
