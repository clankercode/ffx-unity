review see-through-size: land with follow-ups
reviewed head 1e6fd3da (code 774fbcd8); after fixes f6d75b8b

# Review of lane B104 `see-through-size` (Opus medium)

## Findings and fixes (one commit each)

1. **Characters and cloth faded across half the view** (`ClassicSurface.hlsl:96`). Fixed in **f6d75b8b**.
   `SeeThroughClip` ran for `ClassicCharacter` and `ClassicCloth` too (`FFX_CHARACTER`). So with the ellipse at 50-75% of the
   view, NPCs and party members between the camera and the leader dithered away. The lane's own
   `after/m17-classic-y026-half.png` shows a dithered NPC on the cobbles. The fix skips the clip under `FFX_CHARACTER`.
   Scenery and water fade as before. The drift test pins the guard and `docs/dev-tools.md` says so. This reverses
   B41's "characters fade alike", which mattered little with the old small cone.
2. **Per-pixel work while the fade is off** (`SeeThrough.hlsl:61`). Fixed in **2d01272b**. The floor guard's
   `ddx`/`ddy`/`cross`/`rsqrt` ran on every Classic-shader fragment before the radius test, in Game mode and every
   other camera too. The fix returns on the uniform radius first. That is uniform control flow, so the derivatives stay
   valid. The drift test pins it.

No other bugs found. The shader and `SeeThroughKeep` match line for line (the drift test). No new keyword or variant was
added: the change is uniforms plus an overload. The shadow caster and layers are still excluded. The ellipse turns off
when the chest is behind the camera (`zc <= 0.01`). It is centred on the chest's projection, so a leader near the edge
gets a partly off-screen ellipse (smaller visible share, never a wrong one). The NDC radius uses `tanX = tanY * aspect`,
so the share is the same at 16:9, 21:9, 32:9 and 4:3, and at every zoom and field of view (the EditMode tests cover
aspects 16:9 and 4:3). The normal is flipped to face the camera, so ceilings, roofs and an overhead bridge fade, while
floors at or below feet + 0.15 h stay whole. Water at or below the feet stays whole too. Stairs above the feet + 0.4 h
band fade (accepted: they are in the way). Triangle-edge derivatives are per-triangle (flat). A tiny `gn` on distant or
grazing surfaces falls back to the vertex normal. I saw no speckles in 24 pictures.

## Cost (x-left, Radeon RX 5700 XT, Vulkan, 1861×1024, Remastered)

- Game mode, `--bench=besaid`, `--exclusive` (others 0.5% GPU, box CPU 22-25%). Before = release 065 player (51725ba5),
  after = f6d75b8b.
  - work 3.02/4.67/5.13 → 3.05/4.75/5.23 ms (mean/p95/p99)
  - render 0.83/1.12/1.22 → 0.83/1.14/1.26
  - GPU 2.37/3.81/3.91 → 2.39/3.79/3.82
  - Flat, within run noise.
- Third person, the lane's own A/B (`--ops-see-through --ops-cost=10`, windowed, **not exclusive**, others 38% GPU):
  frame 3.334 ms with the fade, 3.277 ms without, **+0.057 ms**. Contended: indicative only.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (with both fixes).
- `tools/unity.sh test EditMode ThirdPersonViewTests`: **18/18 passed**, 0 failed, 0 skipped.
- `tools/unity.sh build linux64`: Succeeded (0 errors). Synced to x-left and x-boss at f6d75b8b.
- Sweep `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, median/worst 6.906/9.284 (0-255).
- `OpsCamerasTest` see-through stage (`--devsave=8 --ops-see-through`):
  - x-left windowed run 1: **FAIL**. One judged view (68°) had chest pixels unchanged with the fade on (diff 0.000;
    leader 2 renderers, 0.004 without them).
  - x-left runs 2 and 3, and x-boss hidden: PASS, but no view was blocked (16/16 "not judged", or nothing in the way).
  - So the 68° failure did not recur and could not be pictured. See follow-up 1.
- `python3 -I tools/check-privacy.py`: clean before each commit.

## Pictures (`.scratch/see-through-size/review/shots/`, x-boss hidden, f6d75b8b)

Besaid village (map 17, yaws 26 and 335) and Kilika residential (map 46, yaw 178), Classic and Remastered, each at
Small / Half / Large plus `-off` (fade suppressed), 24 PNGs. In Besaid y026 Large, the dithered column under the
leader is a stone pillar in front of him (whole in `-off`); the ground behind it shows. In Kilika Large, the thatched roof
fades while the boardwalk and water stay whole.

## Follow-ups (for the lead)

1. **The 68° self-test miss (Besaid, devsave 8, x-left run 1).** The fade was on but did not change the chest's
   pixels. Likely causes: the collider hit lay within the 0.45 h depth ramp (`span` uses the straight-line distance
   while the shader uses forward depth), or the blocker was upward-facing ground above the feet band (floor guard).
   It did not recur in three more runs. Worth making the self-test judge by forward depth like the shader.
2. **"See-through size" isn't saved.** `CameraModes.SeeThroughSize` is a static field, like its sibling
   "Scenery in the way" row: every start is Half, so an old settings file gets Half. A live change applies on the next
   frame (`SeeThroughFade.Set` reads it every frame). If the owner wants it kept, move both rows into `UserSettings`.
3. **Characters no longer fade** (fix 1). If the owner ever wants NPCs in front of the leader to fade, it needs its
   own small radius, not the scenery's half-the-view one.

## Left in `.scratch/see-through-size/review/`

`shots/` (24 PNGs), check/test/build/sync/run/bench/sweep logs, `zoom-npc.png` (the lane picture's dithered NPC).
Run folders on both boxes were cleaned (`tools/xleft.sh clean`, this lane only).
