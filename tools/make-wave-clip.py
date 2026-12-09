#!/usr/bin/env python3
# FFXU (lane B172): writes the anim-wave sample's clip, an original wave made from a few sines (MIT OR Apache-2.0).
# Nothing of the game: the clip is numbers on the canonical person rig (docs/modding.md, API 6).
#
#   python3 -I tools/make-wave-clip.py [out.clip.json]   (default samples/mods/anim-wave/clips/wave.clip.json)
#
# The canonical frame (Unity's, left-handed): y up, the character faces +z, its right is +x; a rotation turns the bone away from its rest
# (a T pose) in that frame. The right arm goes up and the forearm waves; the left arm hangs; the chest sways a little.
import json
import math
import os
import sys

FPS = 30
FRAMES = 30  # one wave a second at x1; the game stretches it over its motion's length


def axis_angle(axis, degrees):
    x, y, z = axis
    n = math.sqrt(x * x + y * y + z * z)
    h = math.radians(degrees) / 2
    s = math.sin(h) / n
    return [x * s, y * s, z * s, math.cos(h)]


def mul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return [
        aw * bx + ax * bw + ay * bz - az * by,
        aw * by - ax * bz + ay * bw + az * bx,
        aw * bz + ax * by - ay * bx + az * bw,
        aw * bw - ax * bx - ay * by - az * bz,
    ]


def track(bone, at):
    out = []
    for f in range(FRAMES):
        out.extend(round(v, 6) for v in at(f / FRAMES * 2 * math.pi))
    return {"bone": bone, "rotations": out}


def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(root, "samples", "mods", "anim-wave", "clips", "wave.clip.json")
    z = (0, 0, 1)
    clip = {
        "format": 1,
        "rig": "person",
        "fps": FPS,
        "frames": FRAMES,
        "loop": True,
        "tracks": [
            # the chest leans a few degrees from side to side
            track("Chest", lambda t: axis_angle(z, 4 * math.sin(t))),
            # the right arm from straight out (+x) to up and a little forward
            track("RightUpperArm", lambda t: mul(axis_angle((1, 0, 0), 15), axis_angle(z, 70 + 5 * math.sin(t)))),
            # the forearm upright, swinging 30 degrees either way: the wave
            track("RightLowerArm", lambda t: axis_angle(z, 95 + 30 * math.sin(t))),
            # the left arm down at the side (from -x toward -y), swinging a touch against the chest
            track("LeftUpperArm", lambda t: axis_angle(z, 75 - 4 * math.sin(t))),
            track("LeftLowerArm", lambda t: axis_angle(z, 80 - 4 * math.sin(t))),
        ],
    }
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        json.dump(clip, f, separators=(",", ":"))
        f.write("\n")
    print(f"wrote {out}: {FRAMES} frames at {FPS} fps, {len(clip['tracks'])} tracks")


if __name__ == "__main__":
    main()
