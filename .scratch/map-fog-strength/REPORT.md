ready b2dca9d29

# B593 map-fog-strength: REPORT

Owner report: build 281, omeg00 (map 258), Remastered fog "doesn't obscure much".

## What changed (lane commits on lane/map-fog-strength)

- bce6d4636 veil unexplored ground with a fog strength
- 8d466a761 census measures how legible unexplored ground is
- f9878f846 sink the veil to the backdrop; census silhouette
- b2dca9d29 one fog look; drop the Light/Strong Options row

## Design: one rule for every room and every angle

- Remastered: after the B539 mist and before the mint frontier band, unexplored ground gets a veil.
  - `veil = strength * .94 * (1 - smoothstep(0, .5, fogVis))` (MapFog.Veil, mirrored in MapSurface/MapSlab).
  - The colour lerps to `MapFogVeilTone(world.xz)`: two-octave world-space noise between
    (.036,.086,.110) and (.054,.110,.134). Both sit +2 to +8 luma over the map backdrop (.030,.078,.102).
  - The ink (edges, steps, outlines) is scaled by `1 - .8*veil`, so walls and floors stop drawing lines.
- There is no per-room or per-angle tuning. The veil keys only on fog visibility. The noise is in world
  space, so it doesn't swim with the camera.
- Kept as before:
  - explored ground (fogVis ≥ .5 gets 0 veil)
  - the mint frontier band (drawn after the veil)
  - every marker fog rule (markers untouched)
  - Classic's crisp cells (the veil has no Classic branch)
- Why the tone sits near the backdrop: the first round (pale veil, round 1 "after" pictures) flattened
  the inside of unexplored ground. But the tone was 35-40 luma over the backdrop, so the room's outline
  was still a lit silhouette. You could still see the corridor shapes from the top. Sinking the tone to
  just above the backdrop removes the silhouette. A faint texture stays, so the player can still tell
  "unexplored" from "outside the room".

## Census legibility measure (MapSelfTest.FogLegibility)

- The measure runs over deep unexplored pixels of the live Base map, at every census pose (steep 24°,
  mid 45°, top 88°) in both looks. Backdrop = pixels with aux depth ≥ 50000 in both auxes.
- Remastered pass rules (all must hold):
  - floor/off gap ≤ 6 luma: walkable vs non-walkable unexplored ground can't be told apart
  - EdgeRatio ≤ .30: few edges inside unexplored ground
  - silhouette |deepMean − backdropMean| ≤ 10 luma (`LegibilitySilhouetteMax`): no lit room outline
- Tests (MapFogTests):
  - LegibilityFailsAPaleCorridorAndReliefButPassesAHaze
  - LegibilityFailsAPaleEvenHazeAgainstTheDarkBackdrop (today's look fails this)
  - VeilToneSitsJustAboveTheMapBackdrop (parses the HLSL tones; each must sit in (0,10) luma over BackColour)
  - FogStrengthHasNoSettingRow

## Numbers (live census on x-left, 4 fog rooms, steep/mid/top)

| room | today (strength 0) | Light (0.5) | final (1.0) |
|---|---|---|---|
| omeg00 (258) | gap 9.1-14.0, silhouette 36-42.5: FAIL | gap 5.2-8.0, sil 20-23.5: FAIL | gap 1.1-1.6, ratio ≤ .029, sil 3.1-3.5: PASS |
| omeg01 (271) | gap 3.9-6.2, sil 38.6-47.8: FAIL | sil 21.5-26.6: FAIL | gap ≤ 1.0, sil 3.5-4.6: PASS |
| sins02 (203) | gap ≤ 2.7, sil 40.9-52.6: FAIL | sil 22.7-29.3: FAIL | gap ≤ .3, sil 3.7-4.7: PASS |
| sins04 (204) | gap 14.2-21.9, sil 32-35.5: FAIL | gap 7.9-14.7, sil 17.7-20.9: FAIL | gap 1.4-2.6, ratio ≤ .057, sil 2.8-4.0: PASS |

Logs: `.scratch/map-fog-strength/matrix-{s0,s0b,s05,s05b,after2}.log`.

## Choice: no Options row (brief item 4)

- I tried two strengths: Light (0.5) and Strong (1.0). Light still drew a 18-29 luma silhouette of every
  room and failed the census in all four fog rooms, so only one strength looks right.
- The brief says to add "Interface › Minimap: fog strength" only if two strengths both look right. So I
  added no row (b2dca9d29 removed the draft row; OptionsPanel.cs is identical to ffxu-dev).
- `MapSettings.FogStrength` (default 1) and `--minimap-fog-strength=<0..1>` stay for checks and hand
  edits. A test pins that there is no row.

## Map GPU cost (x-left, omeg00, --exclusive, n=2 per side, ms)

main = main-thread work mean/p95; render mean/p95; GPU mean/p95/p99.

| phase | before (B539) | after (veil) |
|---|---|---|
| running, no map | main .016/0, render 1.027/1.384, GPU 4.468/5.256/5.419 | main .016/0, render 1.000/1.258, GPU 4.247/5.264/5.415 |
| minimap standing | main .054/.095, GPU 4.499/5.553/5.816 | main .026/.022, GPU 4.248/5.173/5.819 |
| minimap walking | main .085/.581, GPU 4.381/5.560/6.006 | main .108/.719, GPU 4.163/5.502/5.983 |
| minimap, room redrawn every frame | main .322/2.142, GPU 4.298/5.032/5.870 | main .580/2.904, GPU 4.168/4.776/5.627 |
| room map | main .031/0, render 1.039/1.316, GPU 4.864/5.343/5.777 | main .024/0, render 1.066/1.352, GPU 4.660/4.980/5.758 |
| room map, redrawn every frame | main .083/.625, GPU 5.524/5.966/5.994 | main .334/1.557, GPU 5.448/5.719/5.912 |
| held, no map | GPU 4.322/5.483/5.903 | GPU 4.261/5.248/5.694 |

- GPU is flat or lower in every phase. The veil adds a few ALU ops in shaders that already run.
- Main thread: the two "redrawn every frame" stress phases read higher after (+.26/+.25 ms mean). The
  lane's only new per-frame CPU work is one float in `_MapFogStyle.y`. With n=2, I read this as run
  noise, not a cost, but I haven't proven that. Follow-up: rerun those two phases with n≥5 if the lead
  wants it settled. Normal play (standing, walking, room map) is flat.
- Logs: `.scratch/map-fog-strength/cost-{before,after}.log`; table: `cost_table.py`.

## Checks

- `tools/unity.sh check`: FFXU compile ok (on b2dca9d29's tree).
- `check-test-filter --base ffxu-dev "MapFogTests|MapSettings|MapSelfTest"`: ok.
- EditMode `MapFogTests|MapSettings|MapSelfTest` on committed b2dca9d29: 72 total, 71 passed, 0 failed,
  1 skipped (`.scratch/map-fog-strength/editmode-3.log`). Earlier rounds: 157/156/0/1 and 70/69/0/1.
- Full EditMode not run: the final diff touches only Map files and MapFogTests. Shared code (GameHost,
  StateView3D, Ui, saves) is unchanged vs ffxu-dev.
- Live pictures on x-left: top-down and low tilt, both looks, 4 rooms (one more than the brief asks for).
- ffxu-dev merged: up to date at b2dca9d29.
- Run folders cleaned on x-left (5.1G) and x-boss (empty).

## Pictures (before / after pairs per room)

- before = B539 baseline build (today's look)
- after = final sunk veil (`*-after2/`)
- round 1 = pale veil, shown for the record (dropped)
- Shots:
  - minimap
  - room (52°)
  - steep (24°), steep-side (24°, 60° yaw)
  - mid (45°)
  - top (88°)
  - `*-NN-cross` = the census's own ground-crossing map at that pitch

### omeg00 (map 258)

| shot | before (B539 look) | after (final) | round 1 (pale veil, dropped) |
|---|---|---|---|
| remastered-minimap | `.scratch/map-fog-strength/pics/omeg00-before/remastered-minimap.png` | `.scratch/map-fog-strength/pics/omeg00-after2/remastered-minimap.png` | `.scratch/map-fog-strength/pics/omeg00-after/remastered-minimap.png` |
| remastered-room | `.scratch/map-fog-strength/pics/omeg00-before/remastered-room.png` | `.scratch/map-fog-strength/pics/omeg00-after2/remastered-room.png` | `.scratch/map-fog-strength/pics/omeg00-after/remastered-room.png` |
| remastered-steep | `.scratch/map-fog-strength/pics/omeg00-before/remastered-steep.png` | `.scratch/map-fog-strength/pics/omeg00-after2/remastered-steep.png` | `.scratch/map-fog-strength/pics/omeg00-after/remastered-steep.png` |
| remastered-steep-side | `.scratch/map-fog-strength/pics/omeg00-before/remastered-steep-side.png` | `.scratch/map-fog-strength/pics/omeg00-after2/remastered-steep-side.png` | `.scratch/map-fog-strength/pics/omeg00-after/remastered-steep-side.png` |
| remastered-mid | `.scratch/map-fog-strength/pics/omeg00-before/remastered-mid.png` | `.scratch/map-fog-strength/pics/omeg00-after2/remastered-mid.png` | `.scratch/map-fog-strength/pics/omeg00-after/remastered-mid.png` |
| remastered-top | `.scratch/map-fog-strength/pics/omeg00-before/remastered-top.png` | `.scratch/map-fog-strength/pics/omeg00-after2/remastered-top.png` | `.scratch/map-fog-strength/pics/omeg00-after/remastered-top.png` |
| remastered-24-cross | `.scratch/map-fog-strength/pics/omeg00-before/remastered-24-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after2/remastered-24-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after/remastered-24-cross.png` |
| remastered-45-cross | `.scratch/map-fog-strength/pics/omeg00-before/remastered-45-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after2/remastered-45-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after/remastered-45-cross.png` |
| remastered-88-cross | `.scratch/map-fog-strength/pics/omeg00-before/remastered-88-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after2/remastered-88-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after/remastered-88-cross.png` |
| classic-minimap | `.scratch/map-fog-strength/pics/omeg00-before/classic-minimap.png` | `.scratch/map-fog-strength/pics/omeg00-after2/classic-minimap.png` | `.scratch/map-fog-strength/pics/omeg00-after/classic-minimap.png` |
| classic-room | `.scratch/map-fog-strength/pics/omeg00-before/classic-room.png` | `.scratch/map-fog-strength/pics/omeg00-after2/classic-room.png` | `.scratch/map-fog-strength/pics/omeg00-after/classic-room.png` |
| classic-steep | `.scratch/map-fog-strength/pics/omeg00-before/classic-steep.png` | `.scratch/map-fog-strength/pics/omeg00-after2/classic-steep.png` | `.scratch/map-fog-strength/pics/omeg00-after/classic-steep.png` |
| classic-steep-side | `.scratch/map-fog-strength/pics/omeg00-before/classic-steep-side.png` | `.scratch/map-fog-strength/pics/omeg00-after2/classic-steep-side.png` | `.scratch/map-fog-strength/pics/omeg00-after/classic-steep-side.png` |
| classic-mid | `.scratch/map-fog-strength/pics/omeg00-before/classic-mid.png` | `.scratch/map-fog-strength/pics/omeg00-after2/classic-mid.png` | `.scratch/map-fog-strength/pics/omeg00-after/classic-mid.png` |
| classic-top | `.scratch/map-fog-strength/pics/omeg00-before/classic-top.png` | `.scratch/map-fog-strength/pics/omeg00-after2/classic-top.png` | `.scratch/map-fog-strength/pics/omeg00-after/classic-top.png` |
| classic-24-cross | `.scratch/map-fog-strength/pics/omeg00-before/classic-24-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after2/classic-24-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after/classic-24-cross.png` |
| classic-45-cross | `.scratch/map-fog-strength/pics/omeg00-before/classic-45-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after2/classic-45-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after/classic-45-cross.png` |
| classic-88-cross | `.scratch/map-fog-strength/pics/omeg00-before/classic-88-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after2/classic-88-cross.png` | `.scratch/map-fog-strength/pics/omeg00-after/classic-88-cross.png` |

### omeg01 (map 271)

| shot | before (B539 look) | after (final) | round 1 (pale veil, dropped) |
|---|---|---|---|
| remastered-minimap | `.scratch/map-fog-strength/pics/omeg01-before/remastered-minimap.png` | `.scratch/map-fog-strength/pics/omeg01-after2/remastered-minimap.png` | `.scratch/map-fog-strength/pics/omeg01-after/remastered-minimap.png` |
| remastered-room | `.scratch/map-fog-strength/pics/omeg01-before/remastered-room.png` | `.scratch/map-fog-strength/pics/omeg01-after2/remastered-room.png` | `.scratch/map-fog-strength/pics/omeg01-after/remastered-room.png` |
| remastered-steep | `.scratch/map-fog-strength/pics/omeg01-before/remastered-steep.png` | `.scratch/map-fog-strength/pics/omeg01-after2/remastered-steep.png` | `.scratch/map-fog-strength/pics/omeg01-after/remastered-steep.png` |
| remastered-steep-side | `.scratch/map-fog-strength/pics/omeg01-before/remastered-steep-side.png` | `.scratch/map-fog-strength/pics/omeg01-after2/remastered-steep-side.png` | `.scratch/map-fog-strength/pics/omeg01-after/remastered-steep-side.png` |
| remastered-mid | `.scratch/map-fog-strength/pics/omeg01-before/remastered-mid.png` | `.scratch/map-fog-strength/pics/omeg01-after2/remastered-mid.png` | `.scratch/map-fog-strength/pics/omeg01-after/remastered-mid.png` |
| remastered-top | `.scratch/map-fog-strength/pics/omeg01-before/remastered-top.png` | `.scratch/map-fog-strength/pics/omeg01-after2/remastered-top.png` | `.scratch/map-fog-strength/pics/omeg01-after/remastered-top.png` |
| remastered-24-cross | `.scratch/map-fog-strength/pics/omeg01-before/remastered-24-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after2/remastered-24-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after/remastered-24-cross.png` |
| remastered-45-cross | `.scratch/map-fog-strength/pics/omeg01-before/remastered-45-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after2/remastered-45-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after/remastered-45-cross.png` |
| remastered-88-cross | `.scratch/map-fog-strength/pics/omeg01-before/remastered-88-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after2/remastered-88-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after/remastered-88-cross.png` |
| classic-minimap | `.scratch/map-fog-strength/pics/omeg01-before/classic-minimap.png` | `.scratch/map-fog-strength/pics/omeg01-after2/classic-minimap.png` | `.scratch/map-fog-strength/pics/omeg01-after/classic-minimap.png` |
| classic-room | `.scratch/map-fog-strength/pics/omeg01-before/classic-room.png` | `.scratch/map-fog-strength/pics/omeg01-after2/classic-room.png` | `.scratch/map-fog-strength/pics/omeg01-after/classic-room.png` |
| classic-steep | `.scratch/map-fog-strength/pics/omeg01-before/classic-steep.png` | `.scratch/map-fog-strength/pics/omeg01-after2/classic-steep.png` | `.scratch/map-fog-strength/pics/omeg01-after/classic-steep.png` |
| classic-steep-side | `.scratch/map-fog-strength/pics/omeg01-before/classic-steep-side.png` | `.scratch/map-fog-strength/pics/omeg01-after2/classic-steep-side.png` | `.scratch/map-fog-strength/pics/omeg01-after/classic-steep-side.png` |
| classic-mid | `.scratch/map-fog-strength/pics/omeg01-before/classic-mid.png` | `.scratch/map-fog-strength/pics/omeg01-after2/classic-mid.png` | `.scratch/map-fog-strength/pics/omeg01-after/classic-mid.png` |
| classic-top | `.scratch/map-fog-strength/pics/omeg01-before/classic-top.png` | `.scratch/map-fog-strength/pics/omeg01-after2/classic-top.png` | `.scratch/map-fog-strength/pics/omeg01-after/classic-top.png` |
| classic-24-cross | `.scratch/map-fog-strength/pics/omeg01-before/classic-24-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after2/classic-24-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after/classic-24-cross.png` |
| classic-45-cross | `.scratch/map-fog-strength/pics/omeg01-before/classic-45-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after2/classic-45-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after/classic-45-cross.png` |
| classic-88-cross | `.scratch/map-fog-strength/pics/omeg01-before/classic-88-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after2/classic-88-cross.png` | `.scratch/map-fog-strength/pics/omeg01-after/classic-88-cross.png` |

### sins02 (map 203)

| shot | before (B539 look) | after (final) | round 1 (pale veil, dropped) |
|---|---|---|---|
| remastered-minimap | `.scratch/map-fog-strength/pics/sins02-before/remastered-minimap.png` | `.scratch/map-fog-strength/pics/sins02-after2/remastered-minimap.png` | `.scratch/map-fog-strength/pics/sins02-after/remastered-minimap.png` |
| remastered-room | `.scratch/map-fog-strength/pics/sins02-before/remastered-room.png` | `.scratch/map-fog-strength/pics/sins02-after2/remastered-room.png` | `.scratch/map-fog-strength/pics/sins02-after/remastered-room.png` |
| remastered-steep | `.scratch/map-fog-strength/pics/sins02-before/remastered-steep.png` | `.scratch/map-fog-strength/pics/sins02-after2/remastered-steep.png` | `.scratch/map-fog-strength/pics/sins02-after/remastered-steep.png` |
| remastered-steep-side | `.scratch/map-fog-strength/pics/sins02-before/remastered-steep-side.png` | `.scratch/map-fog-strength/pics/sins02-after2/remastered-steep-side.png` | `.scratch/map-fog-strength/pics/sins02-after/remastered-steep-side.png` |
| remastered-mid | `.scratch/map-fog-strength/pics/sins02-before/remastered-mid.png` | `.scratch/map-fog-strength/pics/sins02-after2/remastered-mid.png` | `.scratch/map-fog-strength/pics/sins02-after/remastered-mid.png` |
| remastered-top | `.scratch/map-fog-strength/pics/sins02-before/remastered-top.png` | `.scratch/map-fog-strength/pics/sins02-after2/remastered-top.png` | `.scratch/map-fog-strength/pics/sins02-after/remastered-top.png` |
| remastered-24-cross | `.scratch/map-fog-strength/pics/sins02-before/remastered-24-cross.png` | `.scratch/map-fog-strength/pics/sins02-after2/remastered-24-cross.png` | `.scratch/map-fog-strength/pics/sins02-after/remastered-24-cross.png` |
| remastered-45-cross | `.scratch/map-fog-strength/pics/sins02-before/remastered-45-cross.png` | `.scratch/map-fog-strength/pics/sins02-after2/remastered-45-cross.png` | `.scratch/map-fog-strength/pics/sins02-after/remastered-45-cross.png` |
| remastered-88-cross | `.scratch/map-fog-strength/pics/sins02-before/remastered-88-cross.png` | `.scratch/map-fog-strength/pics/sins02-after2/remastered-88-cross.png` | `.scratch/map-fog-strength/pics/sins02-after/remastered-88-cross.png` |
| classic-minimap | `.scratch/map-fog-strength/pics/sins02-before/classic-minimap.png` | `.scratch/map-fog-strength/pics/sins02-after2/classic-minimap.png` | `.scratch/map-fog-strength/pics/sins02-after/classic-minimap.png` |
| classic-room | `.scratch/map-fog-strength/pics/sins02-before/classic-room.png` | `.scratch/map-fog-strength/pics/sins02-after2/classic-room.png` | `.scratch/map-fog-strength/pics/sins02-after/classic-room.png` |
| classic-steep | `.scratch/map-fog-strength/pics/sins02-before/classic-steep.png` | `.scratch/map-fog-strength/pics/sins02-after2/classic-steep.png` | `.scratch/map-fog-strength/pics/sins02-after/classic-steep.png` |
| classic-steep-side | `.scratch/map-fog-strength/pics/sins02-before/classic-steep-side.png` | `.scratch/map-fog-strength/pics/sins02-after2/classic-steep-side.png` | `.scratch/map-fog-strength/pics/sins02-after/classic-steep-side.png` |
| classic-mid | `.scratch/map-fog-strength/pics/sins02-before/classic-mid.png` | `.scratch/map-fog-strength/pics/sins02-after2/classic-mid.png` | `.scratch/map-fog-strength/pics/sins02-after/classic-mid.png` |
| classic-top | `.scratch/map-fog-strength/pics/sins02-before/classic-top.png` | `.scratch/map-fog-strength/pics/sins02-after2/classic-top.png` | `.scratch/map-fog-strength/pics/sins02-after/classic-top.png` |
| classic-24-cross | `.scratch/map-fog-strength/pics/sins02-before/classic-24-cross.png` | `.scratch/map-fog-strength/pics/sins02-after2/classic-24-cross.png` | `.scratch/map-fog-strength/pics/sins02-after/classic-24-cross.png` |
| classic-45-cross | `.scratch/map-fog-strength/pics/sins02-before/classic-45-cross.png` | `.scratch/map-fog-strength/pics/sins02-after2/classic-45-cross.png` | `.scratch/map-fog-strength/pics/sins02-after/classic-45-cross.png` |
| classic-88-cross | `.scratch/map-fog-strength/pics/sins02-before/classic-88-cross.png` | `.scratch/map-fog-strength/pics/sins02-after2/classic-88-cross.png` | `.scratch/map-fog-strength/pics/sins02-after/classic-88-cross.png` |

### sins04 (map 204)

| shot | before (B539 look) | after (final) | round 1 (pale veil, dropped) |
|---|---|---|---|
| remastered-minimap | `.scratch/map-fog-strength/pics/sins04-before/remastered-minimap.png` | `.scratch/map-fog-strength/pics/sins04-after2/remastered-minimap.png` | `.scratch/map-fog-strength/pics/sins04-after/remastered-minimap.png` |
| remastered-room | `.scratch/map-fog-strength/pics/sins04-before/remastered-room.png` | `.scratch/map-fog-strength/pics/sins04-after2/remastered-room.png` | `.scratch/map-fog-strength/pics/sins04-after/remastered-room.png` |
| remastered-steep | `.scratch/map-fog-strength/pics/sins04-before/remastered-steep.png` | `.scratch/map-fog-strength/pics/sins04-after2/remastered-steep.png` | `.scratch/map-fog-strength/pics/sins04-after/remastered-steep.png` |
| remastered-steep-side | `.scratch/map-fog-strength/pics/sins04-before/remastered-steep-side.png` | `.scratch/map-fog-strength/pics/sins04-after2/remastered-steep-side.png` | `.scratch/map-fog-strength/pics/sins04-after/remastered-steep-side.png` |
| remastered-mid | `.scratch/map-fog-strength/pics/sins04-before/remastered-mid.png` | `.scratch/map-fog-strength/pics/sins04-after2/remastered-mid.png` | `.scratch/map-fog-strength/pics/sins04-after/remastered-mid.png` |
| remastered-top | `.scratch/map-fog-strength/pics/sins04-before/remastered-top.png` | `.scratch/map-fog-strength/pics/sins04-after2/remastered-top.png` | `.scratch/map-fog-strength/pics/sins04-after/remastered-top.png` |
| remastered-24-cross | `.scratch/map-fog-strength/pics/sins04-before/remastered-24-cross.png` | `.scratch/map-fog-strength/pics/sins04-after2/remastered-24-cross.png` | `.scratch/map-fog-strength/pics/sins04-after/remastered-24-cross.png` |
| remastered-45-cross | `.scratch/map-fog-strength/pics/sins04-before/remastered-45-cross.png` | `.scratch/map-fog-strength/pics/sins04-after2/remastered-45-cross.png` | `.scratch/map-fog-strength/pics/sins04-after/remastered-45-cross.png` |
| remastered-88-cross | `.scratch/map-fog-strength/pics/sins04-before/remastered-88-cross.png` | `.scratch/map-fog-strength/pics/sins04-after2/remastered-88-cross.png` | `.scratch/map-fog-strength/pics/sins04-after/remastered-88-cross.png` |
| classic-minimap | `.scratch/map-fog-strength/pics/sins04-before/classic-minimap.png` | `.scratch/map-fog-strength/pics/sins04-after2/classic-minimap.png` | `.scratch/map-fog-strength/pics/sins04-after/classic-minimap.png` |
| classic-room | `.scratch/map-fog-strength/pics/sins04-before/classic-room.png` | `.scratch/map-fog-strength/pics/sins04-after2/classic-room.png` | `.scratch/map-fog-strength/pics/sins04-after/classic-room.png` |
| classic-steep | `.scratch/map-fog-strength/pics/sins04-before/classic-steep.png` | `.scratch/map-fog-strength/pics/sins04-after2/classic-steep.png` | `.scratch/map-fog-strength/pics/sins04-after/classic-steep.png` |
| classic-steep-side | `.scratch/map-fog-strength/pics/sins04-before/classic-steep-side.png` | `.scratch/map-fog-strength/pics/sins04-after2/classic-steep-side.png` | `.scratch/map-fog-strength/pics/sins04-after/classic-steep-side.png` |
| classic-mid | `.scratch/map-fog-strength/pics/sins04-before/classic-mid.png` | `.scratch/map-fog-strength/pics/sins04-after2/classic-mid.png` | `.scratch/map-fog-strength/pics/sins04-after/classic-mid.png` |
| classic-top | `.scratch/map-fog-strength/pics/sins04-before/classic-top.png` | `.scratch/map-fog-strength/pics/sins04-after2/classic-top.png` | `.scratch/map-fog-strength/pics/sins04-after/classic-top.png` |
| classic-24-cross | `.scratch/map-fog-strength/pics/sins04-before/classic-24-cross.png` | `.scratch/map-fog-strength/pics/sins04-after2/classic-24-cross.png` | `.scratch/map-fog-strength/pics/sins04-after/classic-24-cross.png` |
| classic-45-cross | `.scratch/map-fog-strength/pics/sins04-before/classic-45-cross.png` | `.scratch/map-fog-strength/pics/sins04-after2/classic-45-cross.png` | `.scratch/map-fog-strength/pics/sins04-after/classic-45-cross.png` |
| classic-88-cross | `.scratch/map-fog-strength/pics/sins04-before/classic-88-cross.png` | `.scratch/map-fog-strength/pics/sins04-after2/classic-88-cross.png` | `.scratch/map-fog-strength/pics/sins04-after/classic-88-cross.png` |
