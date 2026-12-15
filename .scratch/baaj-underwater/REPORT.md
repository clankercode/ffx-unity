ready 3e8ee20a3

# B381 baaj-underwater: report

Lane `lane/baaj-underwater`. Opus high. Started 14:36 and finished 16:31 (2026-12-15).
Code commits, on top of the prompt commit `d8465f6b1`:

- `c9b7546dd` hold the look below the water in dry rooms: shader, params, sense, 4 tests. +130/−4.
- `3e8ee20a3` underwater census tool and docs: `UnderwaterCensus.cs`, `README.md`, `docs/dev-tools.md`. +570/−1.

## Causes, with evidence

### bjyt02 (map 49): the look and caustics play over the dry platform

- Cause: in bjyt02 the room is dry, but the game draws its own screen-wide underwater overlay.
  - So `UnderwaterSense.Why` is `"overlay"`, and the Remastered look covered the whole view.
  - The shader's depth fade is 1 above the surface, so nothing held the look under the water.
  - The water surface is known (y 121.3). The camera stands on the platform at y 210.6.
  - Caustics, fog, bend, grade and motes all landed on above-water walls, the platform and Tidus.
  - The look was gated per room by the sense, never per pixel by the surface.
- Evidence (pictures with `--underwater-gate=off`, which is the old behaviour, against the fixed build):
  - `pics/bjyt02-above-rem-gateoff.png`: caustic rings, teal fog and motes over the dry stone platform.
  - `pics/bjyt02-above-rem-gateon.png`: the same view with a clean, dry platform. The look is only on the pool below the
    waterline.
  - `pics/bjyt02-under-rem-gateoff.png` (eye under the surface): teal fog and caustics on dry walls above the waterline.
  - `pics/bjyt02-under-rem-gateon.png`: the dry walls stay dry; the look is only on and below the water.
- Evidence (census swim runs, eye 126.1, with the dry column counting look strength on pixels above the surface):
  - Gate off: `dry_mean 0.444`, `gated_frames 0`.
  - Gate on: `dry_mean 0`, `gated_frames 637`.

### bjyt08 (map 295): the screen effects flash

- The underwater pass is barely on here, and this lane's gate does not act in this room.
  - The sense is `"field"`, not `"overlay"`.
  - The room's water plane reads y −4.0 and the eye is at y 15.6, so the look strength is tiny (0.024).
  - Tidus swims down the passage: the picture shows a dark teal haze and a few motes.
- Standing census at ×2 (120 fps):
  - Remastered: 9 cell flashes. Classic: 21.
  - A cell flash is a step of more than 3/255 in a cell of the 16×9 brightness grid that goes there and back within
    2 frames.
  - The flicker left in Remastered is the game's own; Remastered is not worse than the game.
- Walk census at ×1:
  - The look turned off once, at frame 1261 (strength 0.024 → 0, no flip back; `look_flips 1`).
  - At frame 1471, with the look off, the whole view brightened once (+19.4) and then faded evenly. That is a single
    brightening, not a flash.
- 60 fps clips at ×1 and ×2, 180 frames each (`clips/bjyt08-rem-x1-60fps.mp4`, `-x2-60fps.mp4`):
  - Cell there-and-back count: 0 in both.
  - Pixel-level flicker (`pixflick.py`): a mean of 26.5 (×1) and 163 (×2) small pixels per frame. These are moving
    sprites and water, not a screen flash.
  - The flashmaps (`clips/*-flashmap.png`) show those pixels as scattered small spots, not a screen-wide region.
- Conclusion:
  - FFXU's underwater pass causes no flashing in bjyt08.
  - What flickers there matches or is below the game's own (Classic) flicker.
  - No fix was needed for bjyt08 beyond the gate, which only acts in `"overlay"` rooms.
- I could not reproduce the owner's "flash a bit" in either look at ×1 or ×2 from the dev saves.
  - The owner's save was not loaded (rules).
  - If it was a single look-off step, it is the 0.024 → 0 switch at the edge of the field look, too small to see.

## Fix

Commit `c9b7546dd`:

- `UnderwaterLook.shader`:
  - New `_UwGate` = (held, soft band).
  - New `Wet(world)` = held + (1 − held) × under(eye). Below the surface, smoothstep over ±3 units (`GateSoft`).
  - Pixels with `wet ≤ 0` copy the source and exit early: no bend, grade, fog or caustics.
  - The bend and the final mix are scaled by `wet`; motes are scaled by `Wet(mote)`.
  - Sky pixels use a point near the far plane.
- `UnderwaterParams.cs`:
  - `GateOf(sense)` sets the gate only when `UnderwaterSense.GatesBySurface(why, surface)` is true, which needs
    `"overlay"` and a known surface.
  - The eye's side of the surface is eased, so crossing the surface never jumps.
  - The CPU twin `Wet(...)` drives the tests.
  - The dev flag `--underwater-gate=off` gives the old behaviour for A/B.
- `UnderwaterSense.cs`: `GatesBySurface` and `SurfaceForTest`.
- Fully underwater rooms (`"swim"`, `"battle"`, `"field"`) keep today's look exactly: the gate is (0, 0) and wet is 1
  everywhere.

Comparison with Classic:

- In bjyt02, Classic shows the game's own grey-blue overlay haze over the whole view, dry parts included.
  - Pictures: `pics/bjyt02-above-cla.png`, `pics/bjyt02-under-cla.png`.
- Remastered now hides that overlay (B93), as before. It adds caustics, depth fog, bend and motes only below the
  surface, and keeps the dry platform and walls clear.

## Tests that failed first

- `runs/test-red.xml` (before the fix): 68 run, 65 pass, 3 fail.
  - `OnlyAnOverlayRoomIsHeldBelowItsSurface`
  - `AboveTheSurfaceGetsNoLookWhenHeld`
  - `TheGateReachesTheShaderOnlyForAnOverlayRoom`
- `runs/test-red2.xml`: `TheLookNeverJumpsAsTheEyeCrossesTheSurface` failed ("jumps 0.741 → 1.000") with a hard eye
  switch. This is the steady rule: no frame-to-frame jump as the camera crosses the surface. Fixed by easing the eye's
  side.
- `runs/test-green.xml` 68/68 and `runs/test-green2.xml` 69/69 after the fix.

## Census (the class)

Tool: `--underwater-census=DIR`, dev builds only, added in `3e8ee20a3`.

- Specs take the form `SAVE:MAP[:ENT][@X/Z][+dive|+swimS]`; MAP may be a room code.
- Each spec runs in both looks.
- Output: `rooms.tsv`, plus per frame `frames-TAG.tsv` and `cells-TAG.tsv`.
- Columns include the sense, strength, the gate, dry-pixel look and cell flashes.

| Area | Rooms | Sense / look | Above-water look | Cell flashes Rem / Cla |
|---|---|---|---|---|
| Baaj | bjyt02 (saves 1:0, 104:0) | overlay, gated | 0 after (0.444 before) | — |
| Baaj | bjyt04, bjyt05, bjyt06, bjyt07 | dry, no look | none | bjyt05 11/358, bjyt07 86/65 |
| Baaj | bjyt08 (295) | field, weak look (0.024) | not gated | ×2 standing 9/21 |
| Besaid | bsil00, cdsp07 | dry, no look | none | bsil00 1139/0, cdsp07 160/36 |
| Luca | lchb05, lchb08 | dry, no look | none | lchb08 5747/1631 |
| Macalania | maca04, mcyt00, mcyt06 | dry, no look | none | mcyt00 0/0 |
| Sin | sins02 (109:0) | dry, no look | none | — |
| Other | stbv00 (76:0) | field, full look (fully underwater) | n/a | — |

Result: bjyt02 is the only room with this cause (an overlay room with a known surface). The fix covers every such room
by rule, not by id.

Flashes in the other rooms all happen with the look off, so this pass did not cause them:

- bsil00, Remastered 1139 vs Classic 0, in the bottom rows: this is the Remastered water surface while Tidus wades. That
  belongs to the water and flora lanes, not this pass. **Follow-up for the lead.**
- lchb08 (blitz): 5747 vs 1631. The crowd and the sphere pool move.
- cdsp07: 160 vs 36, in the bottom rows. Characters move there.

Not reached:

- Via Purifico swim: **not run**. No developer save reaches it.
- 7:bsil03 and 7:lchb13: refused with "cannot warp while the game is paused" (class2 run, 12 of 14 rooms).

## Pictures (all looked at)

- `pics/bjyt02-above-rem-gateoff.png`: old behaviour. Caustic rings, teal fog and motes on the dry platform and Tidus.
- `pics/bjyt02-above-rem-gateon.png`: fixed. The platform is dry and clear; the look is only in the pool.
- `pics/bjyt02-above-cla.png`: Classic. The game's grey-blue overlay haze covers the whole view.
- `pics/bjyt02-under-rem-gateoff.png`: eye under the water. Teal fog covers the dry walls above the waterline.
- `pics/bjyt02-under-rem-gateon.png`: eye under the water. The walls above the line are dry; the look is on and below the
  water.
- `pics/bjyt02-under-cla.png`: Classic, the same spot, with the game's haze everywhere.
- `after/census-bjyt02-0-rem.png` / `-cla.png`: the census start frame in both looks.
- `after/census-bjyt08-295-walk-rem.png` / `-cla.png`: the bjyt08 walk.
  - Tidus swims in the passage under a dark teal haze, with a weak field look (0.024).
  - Classic shows the game's dark passage.
- `before/bjyt02-start_rem.png` / `_cla.png`: bjyt02 before the fix.
  - Remastered: caustic arcs and teal fog on the dry platform.
  - Classic: the game's own haze.
- `before/underwater-bjyt08-rem-00[0-3].png`: bjyt08 before any change. Tidus swims down the passage under a dark teal haze with a
  few motes; the four frames are steady.
- `clips/underwater-b08-rem-x1-flashmap.png` / `-x2-`: per-pixel flicker maps. Small scattered sprite and water spots
  only.
- Class pictures, looked at during the run but no longer on disk (the box was cleaned before I copied them):
  - bsil00, mcyt00, lchb08, cdsp07, each Remastered and Classic.
  - All are dry with no underwater look in either.

## Clips (60 fps)

- `clips/bjyt08-rem-x1-60fps.mp4`, `clips/bjyt08-rem-x2-60fps.mp4`: 180 frames at 60/1 each, from the ×1 and ×2
  captures.
- Classic clip of bjyt08: **not run**. Classic was compared through the census instead (cell flashes 21 at ×2).

## Cost (bjyt02, x-left, exclusive)

Setup:

- 1861×1024, Vulkan, devsave 104, `--bench=field --bench-seconds=20`.
- Run order: gate on, gate off, gate off 2, gate on 2.
- Values are milliseconds, given as mean / p95 / p99.

| Run | Main work (minus present wait) | Render thread | GPU |
|---|---|---|---|
| gate on | 2.950 / 5.679 / 7.119 | 0.946 / 1.285 / 1.485 | 2.556 / 3.410 / 4.748 |
| gate on 2 | 2.949 / 5.638 / 6.897 | 0.920 / 1.243 / 1.413 | 2.536 / 3.125 / 4.277 |
| gate off | 2.930 / 5.602 / 7.043 | 0.935 / 1.270 / 1.465 | 2.636 / 2.918 / 4.027 |
| gate off 2 | 2.944 / 5.350 / 7.010 | 0.942 / 1.268 / 1.450 | 2.627 / 2.892 / 3.774 |

- Frame gap, for context: about 3.31–3.34 ms either way. GC is about 0.65 KB/frame either way.
- GPU mean is about −0.09 ms with the gate, because dry pixels exit early.
- GPU p95/p99 is +0.2 to +0.5 ms with the gate (the branch splits pixel groups at the waterline).
- Main and render threads are flat.
- Raw JSON: `runs/bench-gate-{on,on2,off,off2}.json`.

## Checks

- `tools/unity.sh check`: "FFXU compile ok", EXIT 0 (`runs/check3.log`).
- `tools/unity.sh test EditMode "Underwater|Caustic|Fx|LiveLook|Water"`: 231/231 pass, EXIT 0
  (`runs/test-final.xml`).
- Player build (Mono, Linux): Succeeded, EXIT 0 (`runs/build8.log`). It is the committed code (built from the
  working tree that became `c9b7546dd` + `3e8ee20a3`).
- Sweep, the exact command:
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/baaj-underwater tools/xleft.sh --host x-left sweep 7 15 27`
  - Result: 3/3 PASS with exact map/update matches. Mean RGB 9.263 / 6.896 / 6.681. EXIT 0.
  - Files: `runs/sweep-report.md`, `runs/sweep.log`.
- Privacy check: clean before each commit.
- Live runs used developer saves 1, 4, 6, 7, 61 and 104 only. No owner saves were loaded or copied.
  - bjyt02 used devsave 104 and dev save 1 with a warp to map 49.
  - bjyt08 used a warp to map 295 via the census spec.

## Lua-first note

The work stayed in C#:

- A URP full-screen pass shader.
- The per-frame C# sense and params that feed its material constants.
- A dev-only census tool.

None of it is UI or element logic that the Lua mod API covers, and the gate must run every frame on the render path.

## Clean-up and leftovers

- x-boss and x-left: `xleft.sh clean` and `clean --all` were run. `/data/shared/ffxu-runs/baaj-underwater` is removed on
  both boxes (714 MB and 228 MB).
- Local `.scratch`: my `unity-*.log`/`.xml`, `sweep/` and `xleft/` are removed, and so are the clip frame PNGs and the
  PID files.
- Left in place:
  - `.scratch/baaj-underwater/` (about 20 MB of evidence: pics, clips, runs, census scripts `flicker.py`,
    `pixflick.py`).
  - The shared `.scratch/*.lock` files.
  - `.scratch/player-builds/` (the build tool's state).
  - The other lanes' folders that came with the worktree.

## Follow-ups

- bsil00: the Remastered water surface flickers in the bottom rows while Tidus wades (1139 vs 0 cell flashes). For the
  water lane.
- Via Purifico swim: needs a dev save to census.
- The census refuses to warp while the game is paused (bsil03, lchb13). It could unpause first.
- GPU p95 is +0.2 to +0.5 ms at the waterline split in bjyt02. Small, but it could be smoothed with a coarser branch.
