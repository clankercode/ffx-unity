"""Index local gd-ffx reference PNG files; called by refs.sh after capture."""
import fcntl
import json
from pathlib import Path
import re
import struct
import sys

root, group, gd, rust, rust_locked, core_source, godot = sys.argv[1:8]
root = Path(root)
manifest = root / "manifest.json"
manifest_lock = manifest.with_suffix(".lock").open("a")
fcntl.flock(manifest_lock, fcntl.LOCK_EX)
images = json.loads(manifest.read_text())["images"] if manifest.exists() else {}
prefix = f"{group}/"
# Keep the provenance of captures from earlier single-save invocations. Only
# the saves with fresh logs, or the UX group as a whole, are replaced.
revisions = dict(gd_ffx_revision=gd, ffx_rust_revision=rust,
                 ffx_rust_locked_dependency_revision=rust_locked or None,
                 ffx_rust_source=core_source, godot_version=godot)


def read_log(path):
    return path.read_text(errors="replace") if path.is_file() else ""


def scene(log, level):
    if not level:
        return None
    if f"map {level} shown (2D layers only)" in log:
        return "2d_layers"
    if re.search(rf"map {re.escape(level)} shown(?: \(remade:.*\))?\s*$", log, re.M):
        return "3d_with_2d_layers" if re.search(rf"map {re.escape(level)}: \d+ 2D layers", log) else "3d"
    return None


def add(png, *, save, level, map_number, kind, log, render_path, update=None, label=None):
    with png.open("rb") as stream:
        header = stream.read(24)
    if header[:8] != b"\x89PNG\r\n\x1a\n" or len(header) != 24 or header[12:16] != b"IHDR":
        raise ValueError(f"not a PNG: {png}")
    width, height = struct.unpack(">II", header[16:24])
    images[png.relative_to(root).as_posix()] = dict(
        **revisions, devsave=save, level=level, map_number=map_number,
        room=scene(log, level), render_path=render_path, width=width, height=height,
        kind=kind, held_update=update, screen=label,
        selftest_passed=bool(re.search(r"^ffx selftest: PASS", log, re.M)),
    )


if group == "ux":
    images = {key: value for key, value in images.items() if not key.startswith(prefix)}
    for png in sorted((root / group).glob("*.png")):
        name = png.stem
        test = next((p for p in ("battle", "save", "load", "autosave") if name.startswith(p)), "ux")
        test = "besaid" if test == "autosave" else test
        if name.startswith(("opening-", "startup-")) or name in {"logo", "autosave-notice"}:
            test = "load"
        log = read_log(root / group / f"{test}.log")
        maps = re.findall(r"ffx: map (\S+) shown", log)
        if test == "battle":
            level = next((item for item in reversed(maps) if item.startswith("/btlmap/")), None)
            # The runtime's World.map remains the field number during battle.
            numbers = re.findall(r'^ffx: +[\d.]+ s .*?\bmap 0x([0-9a-f]+)', log, re.M)
            number = int(numbers[-1], 16) if numbers else None
        elif test == "load":
            # The startup logo/notice is an overlay, not a field map.
            level = next((item for item in reversed(maps) if "/titl/" in item), None) if name.startswith("load-") else None
            number = 0x17 if level else None
        elif test == "besaid":
            level = next((item for item in reversed(maps) if item.startswith("/map/bsil/") and item != "/map/bsil/bsil00/"), None)
            number = 0x14 if level else None
        else:
            level, number = "/map/bsil/bsil00/", 0x46
        add(png, save=None if test == "load" else 7, level=level, map_number=number,
            kind="native_screen", log=log, render_path="classic", label=name)
else:
    for arg in sys.argv[8:]:  # supplied by the driver, not inferred from timestamps
        save = int(arg)
        base = root / group / f"devsave-{save}"
        log = read_log(base.with_suffix(".log"))
        matched = re.search(r"^ffx selftest: PASS \((?:field|battle) (\S+) \(map ([0-9a-f]+)\)", log, re.M)
        level, number = (matched[1], int(matched[2], 16)) if matched else (None, None)
        hold = re.search(r"^ffx selftest: hold: held at update (\d+)", log, re.M)
        for suffix, kind in ((".png", "full"), ("-map.png", "map_only")):
            png = base.with_name(base.name + suffix)
            images.pop(png.relative_to(root).as_posix(), None)
            if png.exists():
                add(png, save=save, level=level, map_number=number, kind=kind,
                    log=log, render_path=group, update=int(hold[1]) if hold else None)

pending = manifest.with_suffix(".json.tmp")
pending.write_text(json.dumps(dict(schema_version=1, images=images), indent=2, sort_keys=True) + "\n")
pending.replace(manifest)
