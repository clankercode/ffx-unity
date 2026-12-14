#!/usr/bin/env -S python3 -I
"""Foliage census: which of a room's materials look like plants (lane R6).

Reads rooms exported by `ffx-import map` (glTF binary, with the importer's `ffx_*` extras) and scores every material
by what it does and what its texture looks like, never by a hand-made list:

- the cut: alpha-tested (MASK), blended, or opaque; the share of the texture the cut removes and how ragged the cut's
  edge is (leaves and fronds have long, broken edges; a fence or a window has straight ones);
- the colour: the share of the kept texels that are green or yellow-green, and their mean;
- the shape of the meshes that use it: two-sided, how upright the faces are, how many separate cards.

It writes, per room, a JSON list of every material with its measures and a class (`leaf-card`, `grass-card`,
`ground-grass`, `frond`, `other`), and a contact sheet of the candidates' textures. Everything it writes
is derived from the game's files: keep it in an ignored folder (`.scratch/`), never in a tracked path.

    tools/foliage-census.py --out .scratch/foliage/census ROOM.glb...
    tools/foliage-census.py --out .scratch/foliage/census --import-dir .scratch/foliage/import/map
"""

import argparse
import colorsys
import io
import json
import math
import struct
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

# The classes, in the order the contact sheet shows them.
CLASSES = ("leaf-card", "frond", "grass-card", "sea-plant", "ground-grass", "other")
FOLIAGE = {"leaf-card", "frond", "grass-card", "sea-plant", "ground-grass"}

# Wind shelter strengths matching Runtime/Look/Foliage/FoliageWindTable.cs (for offline biome classification).
ROOM_WIND = {
    "nagi01": 0.14, "nagi04": 0.14, "nagi05": 0.04, "nagi06": 0.04,
    "slik02": 0.55, "swin00": 0.55, "swin02": 0.55,
    "klyt05": 0.04, "klyt06": 0.04, "klyt07": 0.04, "klyt09": 0.04,
    "klyt10": 0.04, "klyt11": 0.04, "klyt12": 0.04,
    "mtgz06": 0.04, "mtgz07": 0.04,
}
FAMILY_WIND = {
    "klyt": 0.10, "mcfr": 0.10,
    "guad": 0.14, "ikai": 0.14, "lmyt": 0.14,
    "genk": 0.26, "djyt": 0.26, "zkrn": 0.26,
    "bsil": 0.55, "bsvr": 0.55, "bsyt": 0.55,
    "mihn": 0.58, "ptkl": 0.48, "kino": 0.48,
    "luca": 0.42, "lchb": 0.42, "bltz": 0.48,
    "maca": 0.52, "nagi": 0.46, "kami": 0.72,
    "bika": 0.62, "mtgz": 0.66, "stbv": 0.48, "cdsp": 0.48,
    "bjyt": 0.04, "bvyt": 0.04, "mcyt": 0.04, "azit": 0.04,
    "dome": 0.04, "omeg": 0.04, "sins": 0.04, "hiku": 0.04,
    "slik": 0.04, "swin": 0.04,
}


def wind_strength(room):
    """Area wind strength matching FoliageWindTable.ForRoom."""
    r = room.lower().split("_")[0]
    if r in ROOM_WIND:
        return ROOM_WIND[r]
    return FAMILY_WIND.get(r[:4], 0.55)


def classify_biome(room, rows):
    """Room biome & flora kinds matching Runtime/Look/Flora/FloraBiome.cs."""
    w = wind_strength(room)
    if w <= 0.05:
        return "indoor", "none (indoors)"
    leaf_tris = sum(r["mesh"]["triangles"] for r in rows if r["class"] == "leaf-card")
    grass_tris = sum(r["mesh"]["triangles"] for r in rows if r["class"] == "grass-card")
    ground_tris = sum(r["mesh"]["triangles"] for r in rows if r["class"] == "ground-grass")
    ground_mats = sum(1 for r in rows if r["class"] == "ground-grass")
    nat_mats = sum(1 for r in rows if r["class"] in ("leaf-card", "grass-card"))
    nat_tris = leaf_tris + grass_tris
    natural_room = ground_mats >= 2 or (nat_tris >= 3000 and nat_mats >= 6)
    has_water = any(r["water"] for r in rows)
    tall_leaf_mats = 0
    tall_leaf_tris = 0
    for r in rows:
        if r["class"] == "leaf-card" and r["mesh"]["bounds"]:
            h = r["mesh"]["bounds"][1][1] - r["mesh"]["bounds"][0][1]
            if h >= 3.8:
                tall_leaf_mats += 1
                tall_leaf_tris += r["mesh"]["triangles"]
    if 0.05 < w <= 0.12:
        biome = "forest"
    elif 0.12 < w <= 0.30 and (leaf_tris >= 1500 or tall_leaf_mats >= 4):
        biome = "forest"
    elif has_water and tall_leaf_mats >= 10 and tall_leaf_tris >= 6000 and tall_leaf_tris >= 4 * (ground_tris + grass_tris):
        biome = "forest"
    else:
        biome = "field"
    if not natural_room and ground_mats == 0:
        kinds = "upgraded plants only"
    elif biome == "forest":
        kinds = "ferns, clover, bushes, 3D ferns, grass, wildflowers, moss, vines, joint ferns"
    else:
        kinds = "tall grass tufts, meadow grass, wildflowers, seed heads, clover, shrubs (no ferns)"
    return biome, kinds


def read_glb(path):
    data = path.read_bytes()
    if data[:4] != b"glTF":
        raise ValueError(f"{path}: not a glTF binary")
    length = struct.unpack_from("<I", data, 12)[0]
    doc = json.loads(data[20:20 + length])
    offset = 20 + length
    blob = b""
    if offset < len(data):
        blob_len = struct.unpack_from("<I", data, offset)[0]
        blob = data[offset + 8:offset + 8 + blob_len]
    return doc, blob


def view_bytes(doc, blob, index):
    view = doc["bufferViews"][index]
    start = view.get("byteOffset", 0)
    return blob[start:start + view["byteLength"]], view.get("byteStride")


COMPONENTS = {5120: ("b", 1), 5121: ("B", 1), 5122: ("h", 2), 5123: ("H", 2), 5125: ("I", 4), 5126: ("f", 4)}
WIDTHS = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}


def accessor(doc, blob, index):
    acc = doc["accessors"][index]
    raw, stride = view_bytes(doc, blob, acc["bufferView"])
    fmt, size = COMPONENTS[acc["componentType"]]
    width = WIDTHS[acc["type"]]
    stride = stride or size * width
    base = acc.get("byteOffset", 0)
    out = []
    for i in range(acc["count"]):
        values = struct.unpack_from("<" + fmt * width, raw, base + i * stride)
        out.append(values if width > 1 else values[0])
    return out


def texture_image(doc, blob, texture_index):
    if texture_index is None:
        return None
    source = doc["textures"][texture_index].get("source")
    if source is None:
        return None
    image = doc["images"][source]
    if "bufferView" not in image:
        return None
    raw, _ = view_bytes(doc, blob, image["bufferView"])
    return Image.open(io.BytesIO(raw)).convert("RGBA")


def texture_measures(image, cutoff):
    """Colour and cut measures of a texture, on a 64x64 copy (cheap and enough for shares)."""
    small = image.resize((64, 64), Image.Resampling.BOX)
    pixels = list(small.get_flattened_data()) if hasattr(small, "get_flattened_data") else list(small.getdata())
    kept = [p for p in pixels if p[3] >= cutoff * 255]
    cut_share = 1 - len(kept) / len(pixels)
    # ragged edge: kept texels with a cut 4-neighbour, over the square root of the kept area
    alpha = [p[3] >= cutoff * 255 for p in pixels]
    edge = 0
    for y in range(64):
        for x in range(64):
            if not alpha[y * 64 + x]:
                continue
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                nx, ny = x + dx, y + dy
                if 0 <= nx < 64 and 0 <= ny < 64 and not alpha[ny * 64 + nx]:
                    edge += 1
                    break
    ragged = edge / math.sqrt(max(1, len(kept)))
    green = yellow = veg_green = cyan = sand = 0
    mean = [0.0, 0.0, 0.0]
    for r, g, b, _ in kept:
        h, s, v = colorsys.rgb_to_hsv(r / 255, g / 255, b / 255)
        hue = h * 360
        if s > .18 and v > .08:
            if 70 <= hue < 170:
                green += 1
            elif 45 <= hue < 70:
                yellow += 1
            if 56 <= hue < 120:
                veg_green += 1
            elif 120 <= hue < 180:
                cyan += 1
        # Lane B295: sand/desert colour (FoliageRules.SandHueMin/Max and the same saturation/value window)
        if 25 <= hue < 56 and .12 < s < .75 and v > .30:
            sand += 1
        mean[0] += r
        mean[1] += g
        mean[2] += b
    n = max(1, len(kept))
    row_sum, col_sum = [0.0] * 64, [0.0] * 64
    row_cnt, col_cnt = [0] * 64, [0] * 64
    lum_map = [0.0] * (64 * 64)
    lum_sum = lum_sq = 0.0
    for y in range(64):
        for x in range(64):
            idx = y * 64 + x
            r, g, b, a = pixels[idx]
            if a < cutoff * 255:
                continue
            lum = 0.299 * r + 0.587 * g + 0.114 * b
            lum_map[idx] = lum
            lum_sum += lum
            lum_sq += lum * lum
            row_sum[y] += lum
            row_cnt[y] += 1
            col_sum[x] += lum
            col_cnt[x] += 1
    mean_lum = lum_sum / n
    tot_var = lum_sq / n - mean_lum * mean_lum
    # Lane B199: normalized luminance stats (dark crevices, dark tail ratio, fine blade grain)
    if kept:
        mean_norm = mean_lum / 255.0
        norm_lum = [lum_map[i] / 255.0 if alpha[i] else mean_norm for i in range(64 * 64)]
        kept_lum = sorted(lum_map[i] / 255.0 for i in range(64 * 64) if alpha[i])
        p10 = kept_lum[min(len(kept_lum) - 1, int(len(kept_lum) * 0.10))]
        p50 = kept_lum[len(kept_lum) // 2]
        dark_tail_ratio = p10 / p50 if p50 > 1e-4 else 1.0
        deep_dark_share = sum(1 for x in kept_lum if x < mean_norm * 0.50) / len(kept_lum)

        def box_blur_wrap(arr, rad):
            w = 2 * rad + 1
            tmp = [0.0] * (64 * 64)
            for y in range(64):
                row = y * 64
                for x in range(64):
                    tmp[row + x] = sum(arr[row + (x + k) % 64] for k in range(-rad, rad + 1)) / w
            dst = [0.0] * (64 * 64)
            for y in range(64):
                row = y * 64
                for x in range(64):
                    dst[row + x] = sum(tmp[((y + k) % 64) * 64 + x] for k in range(-rad, rad + 1)) / w
            return dst

        b_fine = box_blur_wrap(norm_lum, 1)
        b_broad = box_blur_wrap(norm_lum, 3)
        fine_sq = sum((norm_lum[i] - b_fine[i]) ** 2 for i in range(64 * 64) if alpha[i])
        fine_grain = math.sqrt(fine_sq / len(kept_lum))
        dark_cut = mean_norm * 0.65
        dark_crevice_share = sum(
            1 for i in range(64 * 64) if alpha[i] and norm_lum[i] < b_broad[i] - 0.055 and norm_lum[i] < dark_cut
        ) / len(kept_lum)
    else:
        dark_tail_ratio = 1.0
        deep_dark_share = 0.0
        fine_grain = 0.0
        dark_crevice_share = 0.0
    if tot_var > 1e-3:
        rows = [row_sum[i] / row_cnt[i] if row_cnt[i] else mean_lum for i in range(64)]
        cols = [col_sum[i] / col_cnt[i] if col_cnt[i] else mean_lum for i in range(64)]
        row_var = sum((rows[i] - mean_lum) ** 2 * row_cnt[i] for i in range(64))
        col_var = sum((cols[i] - mean_lum) ** 2 * col_cnt[i] for i in range(64))
        axis_structure = min(1.0, max(row_var, col_var) / (n * tot_var))

        # lane B100 review: sharp bands only (the profile minus its running mean over +-4): a smooth grass edge has none
        def band_energy(profile, weight):
            e = 0.0
            for i in range(64):
                if not weight[i]:
                    continue
                lo, hi = max(0, i - 4), min(63, i + 4)
                d = profile[i] - sum(profile[lo:hi + 1]) / (hi - lo + 1)
                e += d * d * weight[i]
            return e

        band_share = min(1.0, max(band_energy(rows, row_cnt), band_energy(cols, col_cnt)) / (n * tot_var))
        # the mirror test on what is left once each row's and column's mean is taken out
        res = [0.0] * (64 * 64)
        res_var = 0.0
        for y in range(64):
            for x in range(64):
                idx = y * 64 + x
                if alpha[idx]:
                    res[idx] = lum_map[idx] - rows[y] - cols[x] + mean_lum
                    res_var += res[idx] ** 2
        res_var /= n
        mirror_symmetry = 0.0
        if res_var > .02 * tot_var:
            hc = vc = 0.0
            hn = vn = 0
            for y in range(64):
                for x in range(64):
                    idx = y * 64 + x
                    if not alpha[idx]:
                        continue
                    hx = y * 64 + (63 - x)
                    if alpha[hx]:
                        hc += res[idx] * res[hx]
                        hn += 1
                    vy = (63 - y) * 64 + x
                    if alpha[vy]:
                        vc += res[idx] * res[vy]
                        vn += 1
            mirror_symmetry = max(0.0, min(1.0, max(hc / max(1, hn), vc / max(1, vn)) / res_var))
    else:
        axis_structure = 0.0
        band_share = 0.0
        mirror_symmetry = 0.0
    return {
        "cut_share": round(cut_share, 3),
        "ragged": round(ragged, 2),
        "green_share": round(green / n, 3),
        "yellow_green_share": round((green + yellow) / n, 3),
        "veg_green_share": round(veg_green / n, 3),
        "cyan_share": round(cyan / n, 3),
        "sand_share": round(sand / n, 3),
        "mean_lum": round(mean_lum / 255, 3),
        "dark_crevice_share": round(dark_crevice_share, 3),
        "deep_dark_share": round(deep_dark_share, 3),
        "dark_tail_ratio": round(dark_tail_ratio, 3),
        "fine_grain": round(fine_grain, 3),
        "mean_rgb": [round(c / n) for c in mean],
        "axis_structure": round(axis_structure, 3),
        "mirror_symmetry": round(mirror_symmetry, 3),
        "band_share": round(band_share, 3),
    }


def mesh_measures(doc, blob, uses):
    """Shape of the primitives that use a material: triangles, how upright, bounds."""
    tris = 0
    upright = 0.0
    area_sum = 0.0
    up_area = 0.0
    lo = [math.inf] * 3
    hi = [-math.inf] * 3
    for mesh_index, prim in uses:
        positions = accessor(doc, blob, prim["attributes"]["POSITION"])
        indices = accessor(doc, blob, prim["indices"]) if "indices" in prim else list(range(len(positions)))
        for p in positions:
            for k in range(3):
                lo[k] = min(lo[k], p[k])
                hi[k] = max(hi[k], p[k])
        for t in range(0, len(indices) - 2, 3):
            a, b, c = (positions[indices[t + k]] for k in range(3))
            u = [b[k] - a[k] for k in range(3)]
            v = [c[k] - a[k] for k in range(3)]
            n = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]]
            area = math.sqrt(sum(x * x for x in n))
            if area <= 0:
                continue
            tris += 1
            area_sum += area
            upright += area * (1 - abs(n[1]) / area)  # glTF is y-up: an upright face has a level normal
            if abs(n[1]) / area > .7:
                up_area += area / 2  # a floor-like face (either winding): ground the room is made of
    return {
        "triangles": tris,
        "upright_share": round(upright / area_sum, 3) if area_sum else 0,
        "floor_area": round(up_area, 1),
        "bounds": [[round(x, 1) for x in lo], [round(x, 1) for x in hi]] if tris else None,
    }


def classify(m):
    """A class from the measures alone: the rules the runtime will apply (Runtime/Look/Foliage)."""
    cut = m["alpha_mode"] == "MASK" or (m["blend"] and m["depth_write"])
    greenish = m["texture"]["yellow_green_share"] if m["texture"] else 0
    ragged = m["texture"]["ragged"] if m["texture"] else 0
    cut_share = m["texture"]["cut_share"] if m["texture"] else 0
    upright = m["mesh"]["upright_share"]
    if cut and cut_share > .15 and ragged > 3 and greenish > .35:
        return "grass-card" if upright > .6 and m["mesh"]["bounds"] and m["mesh"]["bounds"][1][1] - m["mesh"]["bounds"][0][1] < 4.5 and greenish > .6 else "leaf-card"
    saturation = _saturation(m["texture"]["mean_rgb"]) if m["texture"] else 0
    # a frond: a dry or brown palm leaf, cut, ragged and two-sided (not a white bird or a grey cloth: coloured)
    if cut and cut_share > .15 and ragged > 3 and m["two_sided"] and saturation > .25:
        return "frond"
    # underwater coral, anemones, sea fans and kelp: often one-sided and pink/red/purple/cyan
    if m.get("underwater") and cut and cut_share > .15 and ragged > 3 and (saturation > .18 or greenish > .25):
        return "sea-plant"
    # ground grass: a level, uncut organic vegetation surface (not cloth, rug, sand, dirt, aqua marble, or cracked stone)
    green = m["texture"]["green_share"] if m["texture"] else 0
    veg_green = m["texture"].get("veg_green_share", greenish) if m["texture"] else 0
    cyan_share = m["texture"].get("cyan_share", 0) if m["texture"] else 0
    dark_crevice = m["texture"].get("dark_crevice_share", 0) if m["texture"] else 0
    deep_dark = m["texture"].get("deep_dark_share", 0) if m["texture"] else 0
    dark_tail = m["texture"].get("dark_tail_ratio", 1.0) if m["texture"] else 1.0
    fine_grain = m["texture"].get("fine_grain", 1.0) if m["texture"] else 1.0
    axis_struct = m["texture"].get("axis_structure", 0) if m["texture"] else 0
    mirror_sym = m["texture"].get("mirror_symmetry", 0) if m["texture"] else 0
    band = m["texture"].get("band_share", 0) if m["texture"] else 0
    made_floor = (axis_struct >= .42 and band >= .10) or mirror_sym >= .50
    cracked_or_smooth = dark_crevice >= .082 or (dark_tail < .60 and deep_dark >= .045) or fine_grain < .018
    if (not cut and veg_green >= .45 and cyan_share < .25 and green > .15 and saturation > .35
            and upright < .35 and not made_floor and not cracked_or_smooth):
        return "ground-grass"
    return "other"


def _saturation(rgb):
    _, s, _ = colorsys.rgb_to_hsv(*(c / 255 for c in rgb))
    return s


def census_room(path):
    doc, blob = read_glb(path)
    uses = {}
    for mesh_index, mesh in enumerate(doc.get("meshes", [])):
        for prim in mesh["primitives"]:
            if "material" in prim:
                uses.setdefault(prim["material"], []).append((mesh_index, prim))
    rows = []
    images = {}
    for index, material in enumerate(doc.get("materials", [])):
        extras = material.get("extras", {})
        passes = extras.get("ffx_passes") or []
        first = passes[0] if passes else {}
        switches = set(extras.get("ffx_switches") or [])
        effect = extras.get("ffx_effect", "") or ""
        texture_index = (material.get("pbrMetallicRoughness") or {}).get("baseColorTexture", {}).get("index")
        image = texture_image(doc, blob, texture_index)
        cutoff = (extras.get("ffx_parameters", {}).get("AlphaThreshold") or [material.get("alphaCutoff", .5)])[0] or .5
        row = {
            "material": index,
            "texture": None,
            "texture_path": next(iter((extras.get("ffx_textures") or {}).values()), None),
            "effect": effect.split("/")[-1].split("#")[0],
            "alpha_mode": material.get("alphaMode", "OPAQUE"),
            "blend": first.get("blend") is not None,
            "depth_write": bool(first.get("depth_write", True)),
            "two_sided": "DOUBLE_SIDED" in switches or first.get("cull") == "NONE",
            "water": "water" in effect.lower() or "wave" in effect.lower(),
            "uv_morph": "UV_MORPH" in switches,
            "vertex_colour": "VERTEX_COLOR_ENABLED" in switches,
            "mesh": mesh_measures(doc, blob, uses.get(index, [])),
            "texture_size": list(image.size) if image else None,
        }
        if image is not None:
            row["texture"] = texture_measures(image, cutoff)
            images[index] = image
        row["class"] = "other" if row["water"] else classify(row)
        rows.append(row)
    return rows, images


def contact_sheet(room, rows, images, out):
    shown = [r for r in rows if r["class"] in FOLIAGE]
    shown.sort(key=lambda r: (CLASSES.index(r["class"]), r["material"]))
    if not shown:
        return None
    cell, cols = 136, 8
    rows_n = (len(shown) + cols - 1) // cols
    sheet = Image.new("RGB", (cols * cell, rows_n * (cell + 26) + 24), (40, 40, 44))
    draw = ImageDraw.Draw(sheet)
    font = ImageFont.load_default()
    draw.text((6, 5), f"{room}: {len(shown)} candidates (classes {', '.join(CLASSES[:-1])})", fill=(230, 230, 230), font=font)
    for i, r in enumerate(shown):
        x, y = (i % cols) * cell, 24 + (i // cols) * (cell + 26)
        image = images.get(r["material"])
        if image:
            thumb = image.copy()
            thumb.thumbnail((cell - 8, cell - 8))
            # checkerboard behind the alpha, so the cut shows
            back = Image.new("RGB", thumb.size, (90, 90, 96))
            bd = ImageDraw.Draw(back)
            for cy in range(0, thumb.size[1], 8):
                for cx in range(0, thumb.size[0], 8):
                    if (cx // 8 + cy // 8) % 2:
                        bd.rectangle((cx, cy, cx + 7, cy + 7), fill=(130, 130, 136))
            back.paste(thumb, (0, 0), thumb)
            sheet.paste(back, (x + 4, y + 4))
        t = r["texture"] or {}
        draw.text((x + 4, y + cell - 2), f"#{r['material']} {r['class']}", fill=(255, 230, 120), font=font)
        draw.text((x + 4, y + cell + 10), f"g{t.get('yellow_green_share', 0):.2f} cut{t.get('cut_share', 0):.2f} r{t.get('ragged', 0):.0f}",
                  fill=(200, 200, 200), font=font)
    path = out / f"{room}.png"
    sheet.save(path)
    return path


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("rooms", nargs="*", type=Path, help="room .glb files written by ffx-import map")
    parser.add_argument("--import-dir", type=Path, help="every .glb in this folder")
    parser.add_argument("--out", type=Path, required=True, help="output folder (keep it ignored: .scratch/...)")
    args = parser.parse_args()
    rooms = list(args.rooms)
    if args.import_dir:
        rooms += sorted(args.import_dir.glob("*.glb"))
    if not rooms:
        parser.error("no rooms")
    args.out.mkdir(parents=True, exist_ok=True)
    summary = {}
    for path in rooms:
        room = path.stem
        rows, images = census_room(path)
        (args.out / f"{room}.json").write_text(json.dumps(rows, indent=1))
        sheet = contact_sheet(room, rows, images, args.out)
        counts = {c: sum(1 for r in rows if r["class"] == c) for c in CLASSES}
        tris = {c: sum(r["mesh"]["triangles"] for r in rows if r["class"] == c) for c in CLASSES}
        biome, kinds = classify_biome(room, rows)
        summary[room] = {"materials": len(rows), "biome": biome, "kinds": kinds, "classes": counts, "triangles": tris}
        print(f"{room} [{biome}]: {len(rows)} materials; " + ", ".join(f"{c} {counts[c]} ({tris[c]} tris)" for c in CLASSES if counts[c])
              + f"; kinds: {kinds}" + (f"; sheet {sheet.name}" if sheet else ""))
    (args.out / "summary.json").write_text(json.dumps(summary, indent=1))
    return 0


if __name__ == "__main__":
    sys.exit(main())
