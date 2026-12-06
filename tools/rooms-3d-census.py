#!/usr/bin/env -S python3 -I
"""Census of the painted 2D rooms (lane R13 rooms-3d).

For every level the map catalogue lists with 2D layers it reads, from the player's own game files:

- the layers (`ffx-import map2d`): 2D scenes, layers per scene, each layer's depth (its mesh z; the game draws it at
  10 z), its pixel rectangle and its cut (alpha-tested or blended);
- the game data (`ffx-import gamedata`): each scene's fixed camera (eye, target, field of view, y offset) and the
  walk mesh the map starts with (vertices, triangles, bounds);
- the event scripts (`ffx script disasm`): calls that change the 2D scene (`0x0189` SetMapIdPage, which runs
  `yiSetPreBgPage` and so `Yn_PreBgChangeStage`) or show and hide single layers (`0x800f` MapPartShow,
  `0x8010` MapPartHide).

It writes `OUT/census.json` (one record a level) and `OUT/census.tsv`. Everything under OUT is derived from the game's
files: keep it in an ignored folder (`.scratch/`). `--table` prints the Markdown table for `docs/` (numbers and names
only).

    tools/rooms-3d-census.py --out .scratch/rooms-3d/census
    tools/rooms-3d-census.py --out .scratch/rooms-3d/census --table > docs/rooms-3d-census.md
"""

import argparse
import json
import math
import os
import re
import struct
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LAYER = re.compile(r"scene(\d+)layer(\d+)")
FUNC = re.compile(r"func(?:_facc)?\s+0x([0-9a-fA-F]{4})")
PUSH = re.compile(r"pushimm\s+(-?\d+)")
SCENE_CHANGE = 0x0189
LAYER_SHOW = 0x800F
LAYER_HIDE = 0x8010


def target_dir():
    shared = os.environ.get("FFXU_MAIN_TREE")
    if shared:
        return Path(shared) / ".build/cargo-target/release"
    # a worktree under ../ffx-unity-wt/<lane>: the shared target is the main tree's
    for base in (ROOT, ROOT.parent.parent / "ffx-unity"):
        t = base / ".build/cargo-target/release"
        if (t / "ffx-import").exists():
            return t
    sys.exit("no ffx-import build found (tools/native.sh build linux)")


def run(cmd, out=None):
    r = subprocess.run(cmd, capture_output=True, check=False)
    if r.returncode != 0:
        return None
    if out is not None:
        Path(out).write_bytes(r.stdout)
    return r.stdout


def read_glb(path):
    data = path.read_bytes()
    length = struct.unpack_from("<I", data, 12)[0]
    doc = json.loads(data[20:20 + length])
    blob = b""
    offset = 20 + length
    if offset < len(data):
        n = struct.unpack_from("<I", data, offset)[0]
        blob = data[offset + 8:offset + 8 + n]
    return doc, blob


def floats(doc, blob, index):
    acc = doc["accessors"][index]
    view = doc["bufferViews"][acc["bufferView"]]
    width = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}[acc["type"]]
    start = view.get("byteOffset", 0) + acc.get("byteOffset", 0)
    stride = view.get("byteStride") or 4 * width
    out = []
    for i in range(acc["count"]):
        out.append(struct.unpack_from(f"<{width}f", blob, start + i * stride))
    return out


def layers_of(glb):
    doc, blob = read_glb(glb)
    found = []
    for mesh in doc.get("meshes", []):
        m = LAYER.search(mesh.get("name", ""))
        if not m:
            continue
        prim = mesh["primitives"][0]
        pos = floats(doc, blob, prim["attributes"]["POSITION"])
        xs = [p[0] for p in pos]
        ys = [p[1] for p in pos]
        mat = doc["materials"][prim["material"]] if "material" in prim else {}
        effect = mat.get("extras", {}).get("ffx_effect", "")
        found.append({
            "scene": int(m.group(1)), "layer": int(m.group(2)), "z": round(pos[0][2], 3),
            "rect": [round(min(xs), 1), round(min(ys), 1), round(max(xs), 1), round(max(ys), 1)],
            "alpha": mat.get("alphaMode", "OPAQUE"), "effect": effect.split("#")[0].rsplit("/", 1)[-1],
        })
    found.sort(key=lambda l: (l["scene"], l["layer"]))
    return found


def walk_of(data, map_file):
    files = data.get("mapFiles", {})
    f = files.get(map_file) if map_file else None
    if f is None:
        f = next((v for v in files.values() if v.get("walkMeshes")), None)
    if not f or not f.get("walkMeshes"):
        return None
    pages = sorted(f["walkMeshes"], key=lambda p: p.get("page", 7))
    w = pages[0]
    v = w["vertices"]
    t = w["triangles"]
    pts = [v[i:i + 3] for i in range(0, len(v) - len(v) % 3, 3)]
    tris = [t[i:i + 7] for i in range(0, len(t) - len(t) % 7, 7)]
    walkable = [x for x in tris if (x[6] & 0x7F) not in (1, 14)]
    lo = [min(p[k] for p in pts) for k in range(3)]
    hi = [max(p[k] for p in pts) for k in range(3)]
    area = 0.0
    for x in walkable:
        a, b, c = (pts[x[k]] for k in range(3))
        u = [b[k] - a[k] for k in range(3)]
        w2 = [c[k] - a[k] for k in range(3)]
        cr = [u[1] * w2[2] - u[2] * w2[1], u[2] * w2[0] - u[0] * w2[2], u[0] * w2[1] - u[1] * w2[0]]
        area += 0.5 * math.sqrt(sum(q * q for q in cr))
    return {"pages": len(pages), "vertices": len(pts), "triangles": len(tris), "walkable": len(walkable),
            "min": [round(q, 1) for q in lo], "max": [round(q, 1) for q in hi], "area": round(area, 1)}


def cameras_of(data):
    cams = {}
    for f in data.get("mapFiles", {}).values():
        for c in f.get("cameras", []):
            if c.get("fov", 0) > 0 and c["eye"] != c["target"]:
                cams.setdefault(c["scene"], {"eye": [round(q, 3) for q in c["eye"]],
                                             "target": [round(q, 3) for q in c["target"]],
                                             "fov": round(c["fov"], 3), "yOffset": c.get("yOffset", 0)})
    return cams


def script_calls(asm):
    """Constant arguments pushed just before each scene/layer call (None when not a constant)."""
    calls = {SCENE_CHANGE: [], LAYER_SHOW: [], LAYER_HIDE: []}
    last = None
    for line in asm.splitlines():
        code = line.split(";", 1)[0].strip()
        if not code or code.endswith(":") or code.startswith(("worker ", "e")) and code.endswith(":"):
            continue
        m = FUNC.search(code)
        if m and int(m.group(1), 16) in calls:
            calls[int(m.group(1), 16)].append(last)
        p = PUSH.match(code)
        last = int(p.group(1)) if p else None
    return calls


def census(out, game):
    out.mkdir(parents=True, exist_ok=True)
    t = target_dir()
    imp, ffx = str(t / "ffx-import"), str(t / "ffx")
    cat = json.loads(run([imp, "--game-dir", game, "maps", "--json"]))
    rows = []
    for level in cat["levels"]:
        if not level.get("model_2d"):
            continue
        key = level["key"]
        glb = out / "import/map2d" / f"{key}.glb"
        if not glb.exists():
            run([imp, "--game-dir", game, "--out", str(out / "import"), "map2d", key])
        layers = layers_of(glb) if glb.exists() else []
        raw = run([imp, "--game-dir", game, "gamedata", key])
        data = json.loads(raw) if raw else {}
        cams = cameras_of(data)
        events = []
        for e in level.get("events", []):
            asm = out / "scripts" / f"{e['name']}.asm"
            if not asm.exists():
                asm.parent.mkdir(parents=True, exist_ok=True)
                run([ffx, "script", "disasm", "--game-dir", game, e["script"]], asm)
            calls = script_calls(asm.read_text(errors="replace")) if asm.exists() else {}
            ge = next((g for g in data.get("events", []) if g.get("name") == e["name"]), {})
            events.append({"name": e["name"], "map": e["map"], "walk": walk_of(data, ge.get("mapFile")),
                           "scenePages": calls.get(SCENE_CHANGE, []), "layerShows": calls.get(LAYER_SHOW, []),
                           "layerHides": calls.get(LAYER_HIDE, [])})
        scenes = sorted({l["scene"] for l in layers})
        rows.append({"key": key, "level": level["level"], "area": level.get("area"),
                     "has3d": bool(level.get("model_3d")), "scenes": scenes, "layers": layers, "cameras": cams,
                     "events": events})
        print(f"{key}: {len(layers)} layers in {len(scenes)} scene(s), {len(cams)} camera(s), {len(events)} event(s)",
              file=sys.stderr)
    (out / "census.json").write_text(json.dumps(rows, indent=1))
    with (out / "census.tsv").open("w") as f:
        f.write("key\thas3d\tscenes\tlayers\tdepth_min\tdepth_max\tblended\tcameras\tfov\tevents\tmaps\twalk_tris"
                "\twalk_area\tscene_changes\tlayer_switches\n")
        for r in rows:
            f.write("\t".join(str(x) for x in summary(r)) + "\n")
    return rows


def summary(r):
    zs = [l["z"] for l in r["layers"]]
    walks = [e["walk"] for e in r["events"] if e["walk"]]
    w = max(walks, key=lambda x: x["walkable"]) if walks else None
    sc = sum(len(e["scenePages"]) for e in r["events"])
    ls = sum(len(e["layerShows"]) + len(e["layerHides"]) for e in r["events"])
    fov = sorted({c["fov"] for c in r["cameras"].values()})
    return (r["key"], "3d+2d" if r["has3d"] else "2d", len(r["scenes"]), len(r["layers"]),
            min(zs) if zs else "-", max(zs) if zs else "-", sum(1 for l in r["layers"] if l["alpha"] == "BLEND"),
            len(r["cameras"]), "/".join(f"{x:g}" for x in fov) or "-", len(r["events"]),
            ",".join(str(e["map"]) for e in r["events"]), w["walkable"] if w else 0, w["area"] if w else 0, sc, ls)


def rebuild(r):
    """Whether the room is rebuilt: every 2D scene has its fixed camera (else the layers overlay a moving 3D camera)."""
    if not r["layers"]:
        return "none"
    have = sum(1 for sc in r["scenes"] if str(sc) in r["cameras"] or sc in r["cameras"])
    return "yes" if have == len(r["scenes"]) else "partial" if have else "overlay"


def hardness(r):
    """Many layers, several scenes, scene changes and layer switches: the rooms the rebuild finds hardest."""
    s = summary(r)
    if rebuild(r) != "yes":
        return -1
    return s[3] + 20 * (s[2] - 1) + 5 * s[13] + 2 * s[14]


def table(rows):
    print("| Level | Rebuilt | 3D model | Scenes | Layers | Depth (z) | Cameras | FOV | Maps | Walk tris | Walk area"
          " | Scene calls | Layer switches |")
    print("|---|---|---|---|---|---|---|---|---|---|---|---|---|")
    for r in sorted(rows, key=lambda r: r["key"]):
        if not r["layers"]:
            continue
        s = summary(r)
        print(f"| `{s[0]}` | {rebuild(r)} | {'yes' if s[1] == '3d+2d' else 'no'} | {s[2]} | {s[3]} | {s[4]}..{s[5]}"
              f" | {s[7]} | {s[8]} | {s[10]} | {s[11]} | {s[12]:g} | {s[13]} | {s[14]} |")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", type=Path, required=True)
    ap.add_argument("--game-dir", default=os.environ.get("FFX_GAME_DIR"))
    ap.add_argument("--table", action="store_true", help="print the Markdown table (numbers and names only)")
    ap.add_argument("--hard", type=int, default=0, help="print the N hardest rooms")
    a = ap.parse_args()
    cached = a.out / "census.json"
    if (a.table or a.hard) and cached.exists():
        rows = json.loads(cached.read_text())
    else:
        if not a.game_dir:
            sys.exit("FFX_GAME_DIR or --game-dir is needed")
        rows = census(a.out, a.game_dir)
    if a.table:
        table(rows)
    if a.hard:
        for r in sorted(rows, key=hardness, reverse=True)[:a.hard]:
            print(hardness(r), *summary(r), sep="\t")


if __name__ == "__main__":
    main()
