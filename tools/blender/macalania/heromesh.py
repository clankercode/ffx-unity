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


def report(piece, path):
    lo, hi = piece.bounds()
    print("hero mesh %s: %d vertices, %d triangles, %d inward faces; Blender bounds %s .. %s -> %s"
          % (piece.name, len(piece.v), piece.triangles, piece.check(), tuple(round(x, 3) for x in lo),
             tuple(round(x, 3) for x in hi), path))
