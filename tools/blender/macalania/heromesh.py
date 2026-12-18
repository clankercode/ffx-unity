"""FFXU lane B550: the shared half of the Macalania hero-piece generators (run inside Blender 5, headless).

A generator builds its piece in Blender (metres, Blender's axes: z up) around the piece's own origin and calls
write_mesh(), which writes the text mesh FloraHeroes.ParsePlacements/ParseMesh read:

    v x y z nx ny nz r g b      metres, Unity's axes (x right, y up, z forward)
    t a b c                     0-based, a front face clockwise seen from outside (Unity's rule)

Blender (x, y, z) becomes Unity (x, z, y). That swap is a mirror, and Unity's front faces turn the other way from
Blender's, so every triangle is written reversed. Colours: r thin ice (0 the deep core .. 1 a thin edge), g open
(0 shut in .. 1 open to the sky), b the piece's own held light.

Nothing of the game is read or written here: a generator holds the few anchor numbers it needs (where its room's
lip or wall face runs, in the room's scene units) and builds the rest from a seeded random generator, so the same
seed always gives the same mesh.
"""
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Vector

UNITS_PER_METRE = 10.0


def args(defaults):
    """The script's own arguments (after Blender's `--`): --key value pairs over `defaults` (typed by the default)."""
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = dict(defaults)
    i = 0
    while i < len(argv):
        key = argv[i].lstrip("-").replace("-", "_")
        if key not in out:
            raise SystemExit("unknown argument --%s (known: %s)" % (key, ", ".join(sorted(out))))
        val = argv[i + 1] if i + 1 < len(argv) else ""
        d = out[key]
        out[key] = type(d)(val) if not isinstance(d, bool) else val.lower() in ("1", "true", "yes", "on")
        i += 2
    return out


def clear_scene():
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for coll in (bpy.data.meshes, bpy.data.metaballs, bpy.data.curves, bpy.data.materials):
        for item in list(coll):
            coll.remove(item)


def scene_to_blender(origin, p):
    """A point in the room's scene units (Unity world: x, y up, z) to Blender metres around `origin`."""
    return Vector(((p[0] - origin[0]) / UNITS_PER_METRE, (p[2] - origin[2]) / UNITS_PER_METRE,
                   (p[1] - origin[1]) / UNITS_PER_METRE))


def link(ob):
    bpy.context.scene.collection.objects.link(ob)
    return ob


def object_from_bmesh(name, bm):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    me.update()
    return link(bpy.data.objects.new(name, me))


def evaluated_mesh(ob):
    """The object's mesh with its modifiers applied (a new mesh datablock), in world space."""
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg), preserve_all_data_layers=False, depsgraph=dg)
    me.transform(ob.matrix_world)
    return me


def decimate(ob, ratio):
    if ratio >= 0.999:
        return ob
    m = ob.modifiers.new("decimate", "DECIMATE")
    m.ratio = ratio
    m.use_collapse_triangulate = True
    me = evaluated_mesh(ob)
    ob.modifiers.clear()
    old = ob.data
    ob.data = me
    ob.matrix_world.identity()
    bpy.data.meshes.remove(old)
    return ob


def metaballs_to_object(name, mb_ob):
    """Polygonizes a metaball object into a plain mesh object (world space)."""
    me = evaluated_mesh(mb_ob)
    ob = link(bpy.data.objects.new(name, me))
    bpy.data.objects.remove(mb_ob, do_unlink=True)
    return ob


class Piece:
    """The piece's triangles as they will be written: vertices (Blender metres), normals and colours."""

    def __init__(self, name):
        self.name = name
        self.v = []      # Vector
        self.n = []      # Vector
        self.c = []      # (r, g, b)
        self.t = []      # (a, b, c), Blender's counter-clockwise front

    def add_mesh(self, me, colour_of):
        """Appends a Blender mesh (triangulated here) with smooth vertex normals; colour_of(co, normal) -> (r, g, b)."""
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.triangulate(bm, faces=bm.faces[:])
        bm.normal_update()
        base = len(self.v)
        bm.verts.ensure_lookup_table()
        for vert in bm.verts:
            self.v.append(vert.co.copy())
            nn = vert.normal.copy()
            if nn.length < 1e-9:
                nn = Vector((0, 0, 1))
            self.n.append(nn.normalized())
            self.c.append(colour_of(vert.co, nn))
        for f in bm.faces:
            a, b, c = (x.index for x in f.verts)
            self.t.append((base + a, base + b, base + c))
        bm.free()

    @property
    def triangles(self):
        return len(self.t)

    def check(self):
        """Every face's own normal agrees with its vertices' smooth normals (so the winding is outward)."""
        bad = 0
        for a, b, c in self.t:
            fn = (self.v[b] - self.v[a]).cross(self.v[c] - self.v[a])
            if fn.length < 1e-12:
                continue
            if fn.dot(self.n[a] + self.n[b] + self.n[c]) < 0:
                bad += 1
        return bad

    def bounds(self):
        lo = Vector((min(p.x for p in self.v), min(p.y for p in self.v), min(p.z for p in self.v)))
        hi = Vector((max(p.x for p in self.v), max(p.y for p in self.v), max(p.z for p in self.v)))
        return lo, hi


def write_mesh(piece, path, header_lines=()):
    """Writes the piece in FloraHeroes' text form (Unity axes, Unity's winding)."""
    if len(piece.v) > 65535:
        raise SystemExit("%s: %d vertices (at most 65535)" % (piece.name, len(piece.v)))
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, "w", newline="\n") as f:
        f.write("# FFXU hero piece '%s': %d vertices, %d triangles (metres, Unity's axes)\n"
                % (piece.name, len(piece.v), len(piece.t)))
        for line in header_lines:
            f.write("# %s\n" % line)
        for p, n, c in zip(piece.v, piece.n, piece.c):
            f.write("v %.4f %.4f %.4f %.3f %.3f %.3f %.3f %.3f %.3f\n"
                    % (p.x, p.z, p.y, n.x, n.z, n.y, clamp01(c[0]), clamp01(c[1]), clamp01(c[2])))
        for a, b, c in piece.t:
            f.write("t %d %d %d\n" % (a, c, b))
    os.replace(tmp, path)


def clamp01(x):
    return 0.0 if x < 0 else 1.0 if x > 1 else x


def smoothstep(e0, e1, x):
    t = clamp01((x - e0) / (e1 - e0)) if e1 != e0 else (1.0 if x >= e1 else 0.0)
    return t * t * (3 - 2 * t)


def lerp(a, b, t):
    return a + (b - a) * t


def value_noise_1d(rng_seed):
    """A smooth 1-D noise (seeded): f(x) in about -1..1, one feature a unit of x."""
    r = random.Random(rng_seed)
    table = [r.uniform(-1, 1) for _ in range(1024)]

    def f(x):
        i = math.floor(x)
        t = x - i
        a = table[i % 1024]
        b = table[(i + 1) % 1024]
        return lerp(a, b, t * t * (3 - 2 * t))

    return f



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
        centre += lean_v * (t * t * L) + kink * smoothstep(kink_t - 0.15, kink_t + 0.15, t)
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


def icicle_colour(info):
    """An icicle vertex's (thin, open, glow): thin toward the point and on slim icicles, shut in a little at the root,
    a little held light at the tips of the long ones. info: ("icicle", t along it 0..1, length, radius) in metres."""
    _, t, L, R = info
    thin = clamp01(0.22 + 0.78 * smoothstep(0.08, 0.92, t) + (0.6 - min(R, 0.6)) * 0.25)
    open_ = 0.5 + 0.5 * smoothstep(0.0, 0.35, t)
    glow = 0.3 * smoothstep(0.7, 1.0, t) * smoothstep(4.0, 12.0, L)
    return (thin, open_, glow)


def render_preview(meshes, rock_bm, origin, eye, target, fov, path):
    """Renders the piece (a mesh, or a list of its meshes) over a stand-in for its room's rock (rock_bm, freed here)
    from a camera at eye looking at target (scene units), vertical field of view fov degrees, at half the game's
    1861x1024. A look for the author: the engine's own pictures are what count."""
    mat = bpy.data.materials.new("ice")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (0.55, 0.68, 0.85, 1)
    bsdf.inputs["Roughness"].default_value = 0.35
    for me in meshes if isinstance(meshes, (list, tuple)) else [meshes]:
        link(bpy.data.objects.new(me.name, me))
        for p in me.polygons:
            p.use_smooth = True
        me.materials.append(mat)
    rock_me = bpy.data.meshes.new("rock")
    rock_bm.to_mesh(rock_me)
    rock_bm.free()
    link(bpy.data.objects.new("rock", rock_me))
    rmat = bpy.data.materials.new("rock")
    rmat.use_nodes = True
    rmat.node_tree.nodes.get("Principled BSDF").inputs["Base Color"].default_value = (0.08, 0.1, 0.14, 1)
    rock_me.materials.append(rmat)
    cam_data = bpy.data.cameras.new("cam")
    cam_data.sensor_fit = "VERTICAL"
    cam_data.angle_y = math.radians(fov)
    cam = link(bpy.data.objects.new("cam", cam_data))
    e = scene_to_blender(origin, eye)
    t = scene_to_blender(origin, target)
    cam.location = e
    cam.rotation_mode = "QUATERNION"
    cam.rotation_quaternion = (t - e).to_track_quat("-Z", "Y")
    scn = bpy.context.scene
    scn.camera = cam
    sun = link(bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN")))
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


def report(piece, path):
    lo, hi = piece.bounds()
    print("hero mesh %s: %d vertices, %d triangles, %d inward faces; Blender bounds %s .. %s -> %s"
          % (piece.name, len(piece.v), piece.triangles, piece.check(), tuple(round(x, 3) for x in lo),
             tuple(round(x, 3) for x in hi), path))
