#!/usr/bin/env -S python3 -I
"""Scene census: every 3D room's materials sorted into kinds of surface (lane B404 `macalania-flora`).

The offline twin of `Runtime/Look/Flora/SceneClassifier.cs`: the same facts, the same thresholds, the same order of
rules (keep them in step). For each 3D level in the map catalogue it exports the room (`ffx-import map`) and its game
data (`ffx-import gamedata`: the walk mesh), then reads, per material:

- what it draws as: water, additive or blended, a scrolling (UV-animated) layer, the game's ice shader, the runtime's
  sky test (`SkyToggle.IsSky` over the meshes that use it);
- its texture, with `tools/foliage-census.py`'s measures (the runtime's `FoliageRules.MeasureTexture`) and its
  foliage class (`FoliageRules.Classify`); the mean colour, its hue and its spread;
- its geometry in the room (node transforms applied, metres): height range, widest span, upright share, level area,
  welded islands (count; medians of height, width, triangles), and the median height above the nearest walk floor;
  the median distance from the walkable area and the mean slope.

It writes `rooms/<key>.json` (every material with its facts and kind), `summary.json` (counts per kind per room and
per region) and, with `--sheets`, a contact sheet per room of the textures grouped by kind. Everything it writes is
derived from the game's files: keep it under `.scratch/`. `--table` writes `docs/scene-census.md` from `summary.json`
(numbers and names only). The exports are deleted after each room unless `--keep`.

    tools/scene-census.py --out .scratch/scene-census                 # every 3D room
    tools/scene-census.py --out .scratch/scene-census mcfr00 klyt00   # some rooms
    tools/scene-census.py --out .scratch/scene-census --table docs/scene-census.md
"""

import argparse
import colorsys
import importlib.util
import json
import os
import subprocess
import sys
import time
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent
_spec = importlib.util.spec_from_file_location("foliage_census", ROOT / "tools" / "foliage-census.py")
fc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(fc)

# ---- thresholds: SceneClassifier.cs ----------------------------------------------------------------------------
SKY_AREA_OVER_WALK, SKY_MIN_HEIGHT, SKY_ABOVE_FLOOR, SKY_MAX_ISLANDS = 3.0, 100.0, 30.0, 16
LIGHT_MIN_LUM, LIGHT_MIN_UPRIGHT = .7, .3
CARD_UPRIGHT, CARD_MAX_ISLAND_TRIS, CARD_MIN_ISLAND_HEIGHT = .9, 200.0, 40.0
CARD_FAR_FROM_WALK, CARD_FAR_MIN_HEIGHT = 20.0, 15.0
NARROW_SHARE = .6
TRUNK_UPRIGHT, TRUNK_MIN_HEIGHT, TRUNK_MIN_WIDTH, WALL_UPRIGHT, WALL_MIN_HEIGHT = .7, 8.0, 6.0, .6, 8.0
STACKED_MIN_ISLANDS, STACKED_MIN_ISLAND_TRIS, STACKED_MIN_ISLAND_HEIGHT, STACKED_MAX_ISLAND_WIDTH, STACKED_UPRIGHT = (
    40, 30.0, 1.5, 6.0, .85)
MOUND_MIN_UPRIGHT, MOUND_MAX_UPRIGHT, MOUND_MIN_ISLAND_TRIS = .3, .8, 60.0
MOUND_FLOOR_REACH, MOUND_MAX_WIDTH = 6.0, 30.0
MOUND_MAX_AXIS_STRUCTURE, MOUND_MAX_MIRROR_SYMMETRY = .6, .3
MOUND_BANK_MIN_ISLANDS, MOUND_BANK_MIN_ISLAND_TRIS, MOUND_BANK_MIN_ISLAND_SIZE = 40, 30.0, 1.0
GROUND_MAX_UPRIGHT, GROUND_FLOOR_REACH, GROUND_MIN_AREA, GROUND_MAX_CUT, GROUND_DECAL_UPRIGHT = .4, 8.0, 1.0, .05, .1
CANOPY_MIN_HEIGHT, CANOPY_ABOVE_FLOOR = 38.0, 6.0
CRYSTAL_HUE_MIN, CRYSTAL_HUE_MAX, CRYSTAL_MIN_SATURATION = 165.0, 265.0, .25
ICE_MAX_SATURATION, ICE_MIN_LUM = .25, .5
ROCK_MAX_SATURATION = .15
WOOD_HUE_MIN, WOOD_HUE_MAX, WOOD_MIN_AXIS = 15.0, 50.0, .45
GREEN_HUE_MIN, GREEN_HUE_MAX, GREEN_MIN_SATURATION = 55.0, 160.0, .25
# FoliageRules.cs
MIN_CUT_SHARE, MIN_RAGGED = .15, 3.0
GROUND_MIN_BAND, GROUND_MAX_AXIS, GROUND_MAX_MIRROR, GROUND_MAX_CREVICE = .10, .42, .50, .082
SAND_MIN_SHARE, SAND_MIN_LUM, SAND_MIN_SAT, SAND_MAX_CREVICE, SAND_MIN_DARK_TAIL = .85, .44, .22, .03, .75

KINDS = ("Sky", "Backdrop", "Water", "Light", "GroundSoil", "GroundGrass", "GroundSand", "GroundRock", "GroundCrystal",
         "GroundIce", "GroundWood", "GroundPaving", "Wall", "Trunk", "Mound", "Canopy", "CrystalTree", "CrystalFoliage",
         "Undergrowth", "Prop", "Unknown")
FOLIAGE = {"leaf-card": "Leaf", "grass-card": "Grass", "frond": "Frond", "sea-plant": "SeaPlant", "ground-grass": "Ground"}

# RoomGraphRegions.cs: area prefix -> region id
REGIONS = {
    "bsil": "besaid", "bsvr": "besaid", "bsyt": "besaid", "slik": "ss-liki", "swin": "ss-winno",
    "ptkl": "kilika", "klyt": "kilika", "kilk": "kilika", "lchb": "luca", "luca": "luca", "bltz": "luca",
    "mihn": "miihen", "kino": "mushroom-rock", "djyt": "djose", "genk": "moonflow", "guad": "guadosalam",
    "ikai": "guadosalam", "kami": "thunder-plains", "mcfr": "macalania", "maca": "macalania", "mcyt": "macalania",
    "bika": "bikanel", "azit": "bikanel", "bvyt": "bevelle", "stbv": "bevelle", "nagi": "calm-lands",
    "lmyt": "calm-lands", "mtgz": "gagazet", "zkrn": "zanarkand", "dome": "zanarkand", "hiku": "airship",
    "ssbt": "airship", "sins": "sin", "bjyt": "baaj", "cdsp": "baaj", "znkd": "zanarkand-dream", "omeg": "omega",
}


def region_of(key):
    return REGIONS.get(key[:4], "other")


# ---- the rules (SceneClassifier.Classify) ----------------------------------------------------------------------

def hue_of(rgb):
    h, _, _ = colorsys.rgb_to_hsv(*(c / 255 for c in rgb))
    return h * 360


def is_made_floor(t):
    return (t["axis_structure"] >= GROUND_MAX_AXIS and t["band_share"] >= GROUND_MIN_BAND) or t["mirror_symmetry"] >= GROUND_MAX_MIRROR


def is_sand(f):
    t = f["texture"]
    return (t is not None and not f["cut"] and not f["water"] and t["sand_share"] >= SAND_MIN_SHARE
            and t["mean_lum"] >= SAND_MIN_LUM and f["saturation"] >= SAND_MIN_SAT
            and t["dark_crevice_share"] < SAND_MAX_CREVICE and t["dark_tail_ratio"] >= SAND_MIN_DARK_TAIL)


def ground_kind(f):
    t = f["texture"]
    if t is None:
        return "GroundSoil"
    if f["ice_shader"]:
        return "GroundIce"
    if is_sand(f):
        return "GroundSand"
    hue, sat = f["hue"], f["saturation"]
    cool = CRYSTAL_HUE_MIN <= hue <= CRYSTAL_HUE_MAX
    if cool and sat >= CRYSTAL_MIN_SATURATION:
        return "GroundCrystal"
    if sat <= ICE_MAX_SATURATION and t["mean_lum"] >= ICE_MIN_LUM and (cool or sat <= ROCK_MAX_SATURATION):
        return "GroundIce"
    if WOOD_HUE_MIN <= hue <= WOOD_HUE_MAX and t["axis_structure"] >= WOOD_MIN_AXIS and t["band_share"] >= GROUND_MIN_BAND:
        return "GroundWood"
    if is_made_floor(t):
        return "GroundPaving"
    if t["dark_crevice_share"] >= GROUND_MAX_CREVICE:
        return "GroundRock"
    if GREEN_HUE_MIN <= hue <= GREEN_HUE_MAX and sat >= GREEN_MIN_SATURATION:
        return "GroundGrass"
    if sat <= ROCK_MAX_SATURATION:
        return "GroundRock"
    return "GroundSoil"


def is_bank(f):
    """A bank of many pieces, each a metre or more across and tall (SceneClassifier.IsBank)."""
    return (f["islands"] >= MOUND_BANK_MIN_ISLANDS and f["island_tris"] >= MOUND_BANK_MIN_ISLAND_TRIS
            and f["island_height"] >= MOUND_BANK_MIN_ISLAND_SIZE and f["island_width"] >= MOUND_BANK_MIN_ISLAND_SIZE)


def classify(f):
    if f["water"]:
        return "Water"
    if f["triangles"] == 0:
        return "Unknown"
    height = f["max_y"] - f["min_y"]
    t = f["texture"]
    walk = f["walk_area"] > 0
    # sky
    if f["sky_flag"]:
        return "Sky"
    if walk:
        wide = (f["level_area"] >= SKY_AREA_OVER_WALK * f["walk_area"]
                and (f["islands"] == 0 or f["islands"] <= SKY_MAX_ISLANDS))
        if (f["uv_scroll"] and wide) or (wide and (height >= SKY_MIN_HEIGHT or f["above_walk"] >= SKY_ABOVE_FLOOR)):
            return "Sky"
    if f["additive"] or (f["blended"] and t is not None and t["mean_lum"] >= LIGHT_MIN_LUM
                         and f["upright"] >= LIGHT_MIN_UPRIGHT):
        return "Light"
    ih = f["island_height"] if f["islands"] > 0 else height
    iw = f["island_width"] if f["islands"] > 0 else f["width"]
    it = f["island_tris"] if f["islands"] > 0 else f["triangles"]
    up = f["upright"]
    far = walk and f["from_walk"] >= CARD_FAR_FROM_WALK and ih >= CARD_FAR_MIN_HEIGHT
    if up >= CARD_UPRIGHT and it <= CARD_MAX_ISLAND_TRIS and (ih >= CARD_MIN_ISLAND_HEIGHT or far):
        return "Trunk" if iw < NARROW_SHARE * ih else "Backdrop"
    measured = t is not None
    cool = measured and CRYSTAL_HUE_MIN <= f["hue"] <= CRYSTAL_HUE_MAX
    tall = height >= CANOPY_MIN_HEIGHT or (walk and f["above_walk"] >= CANOPY_ABOVE_FLOOR)
    fol = f["foliage"]
    if fol in ("Leaf", "Grass", "SeaPlant"):
        return "Canopy" if tall else "Undergrowth"
    if fol == "Frond":
        if cool and f["saturation"] >= CRYSTAL_MIN_SATURATION:
            return "CrystalTree" if tall else "CrystalFoliage"
        return "Canopy" if tall else "Undergrowth"
    if fol == "Ground":
        return "GroundGrass"
    ragged = f["cut"] and measured and t["cut_share"] > MIN_CUT_SHARE and t["ragged"] > MIN_RAGGED
    if ragged and cool and f["saturation"] >= CRYSTAL_MIN_SATURATION:
        return "CrystalTree" if tall else "CrystalFoliage"
    if (up <= GROUND_MAX_UPRIGHT and f["level_area"] >= GROUND_MIN_AREA
            and not (f["cut"] and (not measured or t["cut_share"] > GROUND_MAX_CUT) and up > GROUND_DECAL_UPRIGHT)
            and (not walk or f["above_walk"] <= GROUND_FLOOR_REACH)):
        return ground_kind(f)
    if up >= TRUNK_UPRIGHT and ih >= TRUNK_MIN_HEIGHT and iw <= max(TRUNK_MIN_WIDTH, NARROW_SHARE * ih):
        return "Trunk"
    if (not f["cut"] and up >= STACKED_UPRIGHT and height >= CANOPY_MIN_HEIGHT and f["islands"] >= STACKED_MIN_ISLANDS
            and f["island_tris"] >= STACKED_MIN_ISLAND_TRIS and f["island_height"] >= STACKED_MIN_ISLAND_HEIGHT
            and f["island_width"] <= STACKED_MAX_ISLAND_WIDTH):
        return "Trunk"
    tex = f.get("texture") or {}
    if (not f["cut"] and MOUND_MIN_UPRIGHT <= up <= MOUND_MAX_UPRIGHT and iw <= MOUND_MAX_WIDTH
            and (not walk or f["above_walk"] <= MOUND_FLOOR_REACH)
            and (f["islands"] == 0 or it >= MOUND_MIN_ISLAND_TRIS or is_bank(f))
            and (tex.get("axis_structure") or 0) < MOUND_MAX_AXIS_STRUCTURE
            and (tex.get("mirror_symmetry") or 0) < MOUND_MAX_MIRROR_SYMMETRY):
        return "Mound"
    if up >= WALL_UPRIGHT and ih >= WALL_MIN_HEIGHT:
        return "Wall"
    return "Prop"


# ---- geometry --------------------------------------------------------------------------------------------------

def node_matrices(doc):
    """World matrices of every mesh's instances (node transforms applied)."""
    out = {}

    def local(n):
        if "matrix" in n:
            return np.array(n["matrix"], dtype=float).reshape(4, 4).T
        m = np.eye(4)
        x, y, z, w = n.get("rotation", [0, 0, 0, 1])
        r = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                      [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                      [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
        m[:3, :3] = r * np.array(n.get("scale", [1, 1, 1]))
        m[:3, 3] = n.get("translation", [0, 0, 0])
        return m

    def walk(i, parent):
        n = doc["nodes"][i]
        w = parent @ local(n)
        if "mesh" in n:
            out.setdefault(n["mesh"], []).append(w)
        for c in n.get("children", []):
            walk(c, w)

    for s in doc.get("scenes", []):
        for i in s["nodes"]:
            walk(i, np.eye(4))
    return out


def np_accessor(doc, blob, index, dtype):
    return np.asarray(fc.accessor(doc, blob, index), dtype=dtype)


def islands(p, tris):
    """Welded islands (positions rounded to a centimetre): per island its triangle count, height and widest span."""
    if len(tris) == 0:
        return np.zeros(0), np.zeros(0), np.zeros(0)
    q = np.round(p * 100).astype(np.int64) + (1 << 20)
    key = (q[:, 0] << 42) | (q[:, 1] << 21) | q[:, 2]
    _, weld = np.unique(key, return_inverse=True)
    t = weld.ravel()[tris]
    lab = np.arange(weld.max() + 1)
    for _ in range(4096):
        m = np.minimum(np.minimum(lab[t[:, 0]], lab[t[:, 1]]), lab[t[:, 2]])
        new = lab.copy()
        for k in range(3):
            np.minimum.at(new, t[:, k], m)
        new = new[new]
        if np.array_equal(new, lab):
            break
        lab = new
    tl = lab[t[:, 0]]
    order = np.argsort(tl, kind="stable")
    tl = tl[order]
    pts = p[tris[order]]  # (n,3,3)
    lo, hi = pts.min(axis=1), pts.max(axis=1)
    starts = np.flatnonzero(np.r_[True, tl[1:] != tl[:-1]])
    count = np.diff(np.r_[starts, len(tl)])
    glo = np.minimum.reduceat(lo, starts, axis=0)
    ghi = np.maximum.reduceat(hi, starts, axis=0)
    size = ghi - glo
    return count, size[:, 1], np.maximum(size[:, 0], size[:, 2])


def walk_floor(data, key):
    """The level's walk mesh (lowest page, walkable triangles) in the map file's metres: points with their floor
    height (vertices and centroids), the walkable area (m²), and the triangles themselves."""
    files = data.get("mapFiles", {})
    f = next((v for k, v in files.items() if key in k and v.get("walkMeshes")), None)
    f = f or next((v for v in files.values() if v.get("walkMeshes")), None)
    if not f:
        return None
    w = sorted(f["walkMeshes"], key=lambda p: p.get("page", 7))[0]
    v = np.asarray(w["vertices"], dtype=float)
    v = v[: len(v) // 3 * 3].reshape(-1, 3) * np.array([-1, -1, 1]) / 10.0
    t = np.asarray(w["triangles"], dtype=np.int64)
    t = t[: len(t) // 7 * 7].reshape(-1, 7)
    t = t[~np.isin(t[:, 6] & 0x7F, (1, 14))][:, :3]
    t = t[(t < len(v)).all(axis=1)]
    if len(t) == 0:
        return None
    a, b, c = v[t[:, 0]], v[t[:, 1]], v[t[:, 2]]
    area = float(np.linalg.norm(np.cross(b - a, c - a), axis=1).sum() / 2)
    pts = np.concatenate([v[np.unique(t)], (a + b + c) / 3, (a + b) / 2, (b + c) / 2, (c + a) / 2])
    return {"points": pts, "area": area, "tris": (a, b, c)}


def nearest_floor(floor, xz):
    """For points (n,2): the nearest walk sample's height and the horizontal distance to it."""
    fp = floor["points"]
    out_h = np.empty(len(xz))
    out_d = np.empty(len(xz))
    for s in range(0, len(xz), 2048):
        q = xz[s:s + 2048]
        d = (q[:, None, 0] - fp[None, :, 0]) ** 2 + (q[:, None, 1] - fp[None, :, 2]) ** 2
        i = d.argmin(axis=1)
        out_h[s:s + 2048] = fp[i, 1]
        out_d[s:s + 2048] = np.sqrt(d[np.arange(len(q)), i])
    return out_h, out_d


def sky_meshes(doc, blob, mats):
    """SkyToggle.IsSky per mesh: the game's far-background class at 30% of the room, or a scrolling layer centred on
    the room spanning 75% of it; never water, never flat."""
    bounds = {}
    far = 0.0
    for mi, mesh in enumerate(doc["meshes"]):
        lo, hi = np.full(3, np.inf), np.full(3, -np.inf)
        for prim in mesh["primitives"]:
            acc = doc["accessors"][prim["attributes"]["POSITION"]]
            if "min" in acc and "max" in acc:
                lo, hi = np.minimum(lo, acc["min"]), np.maximum(hi, acc["max"])
        if np.isfinite(lo).all():
            bounds[mi] = (lo, hi)
            far = max(far, abs(lo[0]), abs(hi[0]), abs(lo[2]), abs(hi[2]))
    room = 2 * far
    sky = set()
    for mi, mesh in enumerate(doc["meshes"]):
        if mi not in bounds or room <= 0:
            continue
        lo, hi = bounds[mi]
        size, centre = hi - lo, (hi + lo) / 2
        width = max(size[0], size[2])
        names = [mats[p["material"]]["effect"] for p in mesh["primitives"] if "material" in p]
        water = any("water" in n.lower() or "wave" in n.lower() for n in names)
        uv = any("uvanimation" in n.lower() for n in names)
        if water or width <= 0 or size[1] < .05 * width:
            continue
        kind1 = (mesh.get("extras") or {}).get("ffx_dobj_kind") == 1
        if kind1:
            if width >= .3 * room:
                sky.add(mi)
        elif uv and width >= .75 * room and abs(centre[0]) <= .1 * width and abs(centre[2]) <= .1 * width:
            sky.add(mi)
    return sky


def colour_spread(image, cutoff):
    """The kept texels' mean colour and its spread (standard deviation of luminance and of hue, 64x64 copy)."""
    small = np.asarray(image.resize((64, 64)), dtype=float)
    kept = small[small[:, :, 3] >= cutoff * 255][:, :3]
    if len(kept) == 0:
        return None
    lum = kept @ np.array([.299, .587, .114]) / 255
    mx, mn = kept.max(axis=1), kept.min(axis=1)
    coloured = kept[(mx - mn) > 20]
    hue_sd = 0.0
    if len(coloured) > 8:
        r, g, b = (coloured[:, k] / 255 for k in range(3))
        h = np.array([colorsys.rgb_to_hsv(*c)[0] for c in zip(r, g, b)]) * 2 * np.pi
        rlen = np.hypot(np.cos(h).mean(), np.sin(h).mean())
        hue_sd = float(np.degrees(np.sqrt(max(0.0, -2 * np.log(max(rlen, 1e-9))))))
    return {"lum_sd": round(float(lum.std()), 3), "hue_sd": round(hue_sd, 1)}


# ---- one room --------------------------------------------------------------------------------------------------

def census_room(glb, data, key):
    rows, images = fc.census_room(glb)
    doc, blob = fc.read_glb(glb)
    floor = walk_floor(data, key) if data else None
    matrices = node_matrices(doc)
    sky = sky_meshes(doc, blob, rows)
    geo = {}
    for mi, mesh in enumerate(doc["meshes"]):
        for prim in mesh["primitives"]:
            m = prim.get("material")
            if m is None:
                continue
            p = np_accessor(doc, blob, prim["attributes"]["POSITION"], float)
            idx = (np_accessor(doc, blob, prim["indices"], np.int64) if "indices" in prim
                   else np.arange(len(p), dtype=np.int64))
            idx = idx[: len(idx) // 3 * 3].reshape(-1, 3)
            col = None
            if "COLOR_0" in prim["attributes"]:
                c = np_accessor(doc, blob, prim["attributes"]["COLOR_0"], float)
                if c.ndim == 2 and c.shape[1] >= 3:
                    col = c[:, :3] / (255.0 if c.max() > 1.5 else 1.0)
            for w in matrices.get(mi, [np.eye(4)]):
                pw = (np.c_[p, np.ones(len(p))] @ w.T)[:, :3]
                g = geo.setdefault(m, {"p": [], "t": [], "c": [], "n": 0, "sky": 0, "all": 0})
                g["t"].append(idx + g["n"])
                g["p"].append(pw)
                g["c"].append(col if col is not None else np.full((len(p), 3), np.nan))
                g["n"] += len(p)
                g["all"] += len(idx)
                if mi in sky:
                    g["sky"] += len(idx)
    out = []
    for r in rows:
        g = geo.get(r["material"])
        t = r["texture"]
        f = {
            "material": r["material"], "texture_name": Path(r["texture_path"] or "").name, "effect": r["effect"],
            "texture": t, "foliage": FOLIAGE.get(r["class"]),
            "cut": r["alpha_mode"] == "MASK" or (r["blend"] and r["depth_write"]),
            "water": r["water"], "blended": r["blend"],
            "additive": "additive" in r["effect"].lower(),
            "uv_scroll": "uvanimation" in r["effect"].lower(),
            "ice_shader": "ice" in r["effect"].lower(),
            "saturation": fc._saturation(t["mean_rgb"]) if t else 0.0,
            "hue": hue_of(t["mean_rgb"]) if t else 0.0,
            "walk_area": round(floor["area"], 1) if floor else 0.0,
            "triangles": 0, "upright": 0.0, "level_area": 0.0, "min_y": 0.0, "max_y": 0.0, "width": 0.0,
            "above_walk": 0.0, "from_walk": 0.0, "slope": 0.0, "light": None,
            "islands": 0, "island_height": 0.0, "island_width": 0.0, "island_tris": 0.0, "sky_flag": False,
        }
        if g:
            p = np.concatenate(g["p"])
            tri = np.concatenate(g["t"])
            a, b, c = p[tri[:, 0]], p[tri[:, 1]], p[tri[:, 2]]
            n = np.cross(b - a, c - a)
            s = np.linalg.norm(n, axis=1)
            ok = s > 0
            if ok.any():
                tri, a, b, c, n, s = tri[ok], a[ok], b[ok], c[ok], n[ok], s[ok]
                ny = np.abs(n[:, 1]) / s
                f["triangles"] = int(len(tri))
                f["upright"] = round(float((s * (1 - ny)).sum() / s.sum()), 3)
                f["level_area"] = round(float((s[ny > .7] / 2).sum()), 1)
                f["slope"] = round(float(((1 - ny) * s).sum() / s.sum()), 3)
                f["min_y"], f["max_y"] = round(float(p[:, 1].min()), 2), round(float(p[:, 1].max()), 2)
                f["width"] = round(float(max(np.ptp(p[:, 0]), np.ptp(p[:, 2]))), 2)
                cnt, ih, iw = islands(p, tri)
                f["islands"] = int(len(cnt))
                f["island_height"] = round(float(np.median(ih)), 2)
                f["island_width"] = round(float(np.median(iw)), 2)
                f["island_tris"] = round(float(np.median(cnt)), 1)
                f["sky_flag"] = g["sky"] * 2 > g["all"]
                if floor:
                    cen = (a + b + c) / 3
                    if len(cen) > 4000:
                        cen = cen[np.random.default_rng(len(cen)).choice(len(cen), 4000, replace=False)]
                    fh, fd = nearest_floor(floor, cen[:, [0, 2]])
                    f["above_walk"] = round(float(np.median(cen[:, 1] - fh)), 2)
                    f["from_walk"] = round(float(np.median(fd)), 2)
                vc = np.concatenate(g["c"])
                vc = vc[~np.isnan(vc).any(axis=1)]
                if len(vc) and t:
                    f["light"] = round(float((vc @ np.array([.299, .587, .114])).mean() * t["mean_lum"]), 3)
        if r["material"] in images:
            f["spread"] = colour_spread(images[r["material"]], .5 if f["cut"] else 0)
        f["kind"] = classify(f)
        f["saturation"], f["hue"] = round(f["saturation"], 3), round(f["hue"], 1)
        out.append(f)
    walk_fit = None
    if floor and geo:
        allp = np.concatenate([np.concatenate(g["p"]) for g in geo.values()])
        sample = allp[np.random.default_rng(1).choice(len(allp), min(len(allp), 8000), replace=False)]
        fp = floor["points"][:: max(1, len(floor["points"]) // 400)]
        d = np.sqrt(((fp[:, None, :] - sample[None, :, :]) ** 2).sum(axis=2)).min(axis=1)
        walk_fit = round(float(np.median(d)), 2)
    return out, images, {"walk_area": round(floor["area"], 1) if floor else 0.0, "walk_fit": walk_fit}


def contact_sheet(key, rows, images, path):
    from PIL import Image, ImageDraw, ImageFont
    shown = sorted(rows, key=lambda r: (KINDS.index(r["kind"]), r["material"]))
    cell, cols = 128, 10
    n = len(shown)
    sheet = Image.new("RGB", (cols * cell, max(1, (n + cols - 1) // cols) * (cell + 24) + 22), (40, 40, 44))
    d = ImageDraw.Draw(sheet)
    font = ImageFont.load_default()
    d.text((6, 4), f"{key}: {n} materials by kind", fill=(230, 230, 230), font=font)
    for i, r in enumerate(shown):
        x, y = (i % cols) * cell, 22 + (i // cols) * (cell + 24)
        im = images.get(r["material"])
        if im is not None:
            th = im.copy()
            th.thumbnail((cell - 8, cell - 8))
            back = Image.new("RGB", th.size, (255, 0, 255))
            back.paste(th, (0, 0), th)
            sheet.paste(back, (x + 4, y + 4))
        d.text((x + 4, y + cell - 4), f"#{r['material']} {r['kind']}", fill=(255, 230, 120), font=font)
        d.text((x + 4, y + cell + 8), f"up{r['upright']:.2f} aw{r['above_walk']:.0f} h{r['max_y'] - r['min_y']:.0f}",
               fill=(200, 200, 200), font=font)
    sheet.save(path)


# ---- the run ---------------------------------------------------------------------------------------------------

def importer():
    for base in (os.environ.get("FFXU_MAIN_TREE"), ROOT, ROOT.parent.parent / "ffx-unity"):
        if base:
            p = Path(base) / ".build/cargo-target/release/ffx-import"
            if p.exists():
                return str(p)
    sys.exit("no ffx-import build found (tools/native.sh build linux)")


def game_dir():
    g = os.environ.get("FFX_GAME_DIR")
    if g:
        return g
    r = subprocess.run([str(ROOT / "tools/find-game.sh")], capture_output=True, text=True, check=False)
    if r.returncode != 0 or not r.stdout.strip():
        sys.exit("no game folder (set FFX_GAME_DIR)")
    return r.stdout.strip().splitlines()[-1]


def one(job):
    key, out, imp, game, keep, sheets = job
    began = time.time()
    exp = out / "import"
    glb = exp / "map" / f"{key}.glb"
    if not glb.exists():
        subprocess.run([imp, "--game-dir", game, "--out", str(exp), "map", key], capture_output=True, check=False)
    if not glb.exists():
        return key, None, "export failed"
    raw = subprocess.run([imp, "--game-dir", game, "gamedata", key], capture_output=True, check=False)
    data = json.loads(raw.stdout) if raw.returncode == 0 and raw.stdout else None
    try:
        rows, images, room = census_room(glb, data, key)
    except Exception as e:  # noqa: BLE001 - one bad room never stops the census
        return key, None, f"{type(e).__name__}: {e}"
    room.update({"key": key, "region": region_of(key), "materials": rows})
    (out / "rooms" / f"{key}.json").write_text(json.dumps(room, indent=1))
    if sheets:
        contact_sheet(key, rows, images, out / "sheets" / f"{key}.png")
    if not keep:
        for f in (exp / "map").glob(f"{key}.*"):
            f.unlink()
    return key, room_summary(room), f"{time.time() - began:.1f} s"


def room_summary(room):
    """A room's line in summary.json: its region, walk area and fit, and its materials counted by kind."""
    counts, tris = {}, {}
    for r in room["materials"]:
        counts[r["kind"]] = counts.get(r["kind"], 0) + 1
        tris[r["kind"]] = tris.get(r["kind"], 0) + r["triangles"]
    return {"region": room["region"], "walk_area": room["walk_area"], "walk_fit": room["walk_fit"],
            "materials": len(room["materials"]), "counts": counts, "triangles": tris}


def reclassify(out):
    """Apply the current rules to every saved room (rooms/*.json) without exporting anything again; returns the
    materials whose kind changed."""
    summary = {"rooms": {}, "failed": {}}
    changed = []
    for path in sorted((out / "rooms").glob("*.json")):
        room = json.loads(path.read_text())
        for f in room["materials"]:
            kind = classify(f)
            if kind != f["kind"]:
                changed.append((room["key"], f["material"], f["kind"], kind))
                f["kind"] = kind
        path.write_text(json.dumps(room, indent=1))
        summary["rooms"][room["key"]] = room_summary(room)
    (out / "summary.json").write_text(json.dumps(summary, indent=1, sort_keys=True))
    return changed


def table(summary, path):
    rooms = summary["rooms"]
    regions = {}
    for key, s in rooms.items():
        reg = regions.setdefault(s["region"], {"rooms": 0, "counts": {}})
        reg["rooms"] += 1
        for k, v in s["counts"].items():
            reg["counts"][k] = reg["counts"].get(k, 0) + v
    short = {"Sky": "sky", "Backdrop": "bd", "Water": "wat", "Light": "lit", "GroundSoil": "soil", "GroundGrass": "grass",
             "GroundSand": "sand", "GroundRock": "rock", "GroundCrystal": "crys", "GroundIce": "ice",
             "GroundWood": "wood", "GroundPaving": "pave", "Wall": "wall", "Trunk": "trunk", "Mound": "mound",
             "Canopy": "canopy", "CrystalTree": "c-tree", "CrystalFoliage": "c-fol", "Undergrowth": "under",
             "Prop": "prop", "Unknown": "?"}
    total = {}
    for s in rooms.values():
        for k, v in s["counts"].items():
            total[k] = total.get(k, 0) + v
    lines = [
        "# Scene census: every 3D room's surfaces by kind (lane B404 `macalania-flora`)",
        "",
        "Numbers and names only, made by `tools/scene-census.py --out .scratch/scene-census` from the player's own game",
        "files (`ffx-import map`, `gamedata`) and regenerated with `--table`. The tool applies the rules of",
        "`Runtime/Look/Flora/SceneClassifier.cs` (same facts, thresholds and order) to every material of every 3D room;",
        "a region's flora set (`FloraRegions`) reads these kinds to decide where its pieces grow, hang and sit.",
        "",
        "Kinds: **sky**, **bd** painted backdrop card, **wat** water, **lit** light/glow card; ground by type: **soil**,",
        "**grass**, **sand**, **rock**, **crys** crystal, **ice**, **wood**, **pave** paving; **wall** cliff or wall,",
        "**trunk** trunk or column, **mound** low lumps with an unpatterned texture (roots, root mounds, boulders;",
        "natural or not), **canopy** leaf cards high up, **c-tree** crystal tree cards high up, **c-fol** crystal cards",
        "near the floor, **under** leaf/grass cards near the floor, **prop**.",
        "",
        f"**{len(rooms)}** rooms, **{sum(s['materials'] for s in rooms.values())}** materials. Walk fit is the median",
        "distance (m) from walk-mesh samples to the room's geometry: under 1 m means the walk mesh lines up with the room.",
        "",
        "## All rooms",
        "",
        "| " + " | ".join(short[k] for k in KINDS if total.get(k)) + " |",
        "|" + "---:|" * sum(1 for k in KINDS if total.get(k)),
        "| " + " | ".join(str(total[k]) for k in KINDS if total.get(k)) + " |",
        "",
        "## Per region (materials per kind)",
        "",
    ]
    cols = [k for k in KINDS if total.get(k)]
    lines.append("| Region | Rooms | " + " | ".join(short[k] for k in cols) + " |")
    lines.append("|---|---:|" + "---:|" * len(cols))
    for name in sorted(regions):
        reg = regions[name]
        lines.append(f"| {name} | {reg['rooms']} | " + " | ".join(str(reg["counts"].get(k, 0) or "") for k in cols) + " |")
    lines += ["", "## Per room", "",
              "| Room | Region | Walk m² | Fit | Mats | " + " | ".join(short[k] for k in cols) + " |",
              "|---|---|---:|---:|---:|" + "---:|" * len(cols)]
    for key in sorted(rooms):
        s = rooms[key]
        fit = "" if s["walk_fit"] is None else f"{s['walk_fit']:.1f}"
        lines.append(f"| {key} | {s['region']} | {s['walk_area']:.0f} | {fit} | {s['materials']} | "
                     + " | ".join(str(s["counts"].get(k, 0) or "") for k in cols) + " |")
    if summary.get("failed"):
        lines += ["", "Not read: " + ", ".join(f"{k} ({v})" for k, v in sorted(summary["failed"].items())) + "."]
    Path(path).write_text("\n".join(lines) + "\n")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("rooms", nargs="*", help="level keys (default: every level with a 3D model)")
    ap.add_argument("--out", type=Path, required=True, help="output folder (keep it ignored: .scratch/...)")
    ap.add_argument("--jobs", type=int, default=6)
    ap.add_argument("--keep", action="store_true", help="keep the exported rooms")
    ap.add_argument("--sheets", action="store_true", help="a contact sheet per room, textures grouped by kind")
    ap.add_argument("--table", metavar="MD", help="write the markdown table from OUT/summary.json and stop")
    ap.add_argument("--reclassify", action="store_true",
                    help="apply the current rules to OUT/rooms/*.json (no export) and print what changed")
    args = ap.parse_args()
    if args.reclassify:
        for key, mat, old, new in reclassify(args.out):
            print(f"{key} #{mat}: {old} -> {new}")
        return 0
    if args.table:
        table(json.loads((args.out / "summary.json").read_text()), args.table)
        return 0
    imp, game = importer(), game_dir()
    keys = args.rooms
    if not keys:
        cat = json.loads(subprocess.run([imp, "--game-dir", game, "maps", "--json"], capture_output=True,
                                        check=True).stdout)
        # field rooms only: battle maps (/btlmap/, keys like mcfr00_a) have no walk mesh, and ffx-import writes them
        # under the field room's file name, so exporting both at once would mix them up
        keys = sorted({lv["key"] for lv in cat["levels"]
                       if lv.get("model_3d") and not lv.get("level", "").startswith("/btlmap/")})
    for d in ("rooms", "import/map", "sheets"):
        (args.out / d).mkdir(parents=True, exist_ok=True)
    summary_path = args.out / "summary.json"
    summary = json.loads(summary_path.read_text()) if summary_path.exists() else {"rooms": {}, "failed": {}}
    jobs = [(k, args.out, imp, game, args.keep, args.sheets) for k in keys]
    with ProcessPoolExecutor(max_workers=max(1, args.jobs)) as pool:
        for key, s, note in pool.map(one, jobs):
            if s is None:
                summary["failed"][key] = note
                print(f"{key}: FAILED {note}", file=sys.stderr)
                continue
            summary["failed"].pop(key, None)
            summary["rooms"][key] = s
            print(f"{key} [{s['region']}] {s['materials']} mats, walk {s['walk_area']:.0f} m² fit {s['walk_fit']}: "
                  + ", ".join(f"{k} {v}" for k, v in sorted(s["counts"].items())) + f" ({note})", file=sys.stderr)
    summary_path.write_text(json.dumps(summary, indent=1, sort_keys=True))
    return 0


if __name__ == "__main__":
    sys.exit(main())
