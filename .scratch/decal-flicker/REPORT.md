ready 7dbea05d9

# B503 decal-flicker — rework 2: the glyph glow is a one-shot settle fade, not a repeating pulse; glyph-masked flicker stays 0 before and after

Reworked per the lead's pulse note: the earlier glyph-masked zero was measured while the glyph was dark,
and a single-frame identification grab is unreliable — the glyph's teal glow fades out within ~1 s of the
camera pose being taken. The instrument now scans 60 frames after posing and keeps the largest glyph
cluster as the identification frame (logging the scan's min–max range), then measures the glow itself over
240-frame windows at Remastered/Classic × ×1/×2 game speed. Both trees re-ran with the identical
instrument.

## (0) The pulse, measured (the lead's two questions)
- **Was the mask built on a dim frame?** Partly. The after column's earlier mask (2146 px) was caught
  mid-fade and was genuine, but measurement then ran in the fully-off steady state. The before column's
  single-frame grabs caught 38 px and 0 px — that is why they failed. With the settle scan both columns
  catch the true bright peak: **246 cluster cells / 4960 px (after) and 246 / 4961 px (before)**, bbox
  632–823 × 700–811. The scans answer the question directly: **after scan 0..246 cells, before scan
  7..246 cells over 60 frames** — the glow is at full brightness when the pose is first taken and is gone
  by the end of the 1-second scan.
- **Does the glow pulse, and does it step?** There is **no repeating pulse** to period-measure in our
  build at this game state. After the one-shot settle fade the glow is completely off and the frame is
  completely static: all four pulse windows (rem1/rem2/cla1/cla2, 240 frames ≈ 4 s each, glyph rect
  208×128 rem / 228×164 cla) show **teal 0 px throughout, rect max g frozen at exactly 43 (Remastered) /
  53 (Classic), biggest frame-to-frame step 0/255, steps ≥4: 0, rect flicker 0 px** — identical in both
  trees, at ×1 and ×2 (no rate difference to measure; `pulse.tsv` per frame). Nothing animates at 30 Hz
  or at any other rate, and the fade is a one-shot at settle (≤60 frames from 246 cells to 0), not a
  stepped loop.
- **What this means:** the glyph's visible glow is state-driven — the owner's state has the room's teal
  glyph-glow active (their frame shows glyph pixels g 96–192), while our devsave-6 warp into omeg00
  entrance 2 shows one settle flash that fades and stays off. In our build the owner's "flicker" therefore
  cannot be a glow animation artifact: there is none in the steady state, in either tree, either look,
  either speed. The glyph-masked measurement below is now anchored on the true bright-phase mask.
- Caveat, stated plainly: the per-frame profile of the one-shot fade itself is not recorded (the scan
  keeps min/max cells, and pulse.tsv starts after the fade); the steady state — which is what the owner
  would see standing there — is measured per-frame and is exactly static.

## (1) What the green glyph is
The owner's glyph is the bright teal diamond panel on the low carved wall beside Tidus in omeg00. The
owner-mode probe solo-draws every enabled non-Canvas renderer whose projected bounds overlap the glyph
region and re-counts glyph pixels:
- Exactly **one** renderer overlaps: the whole-room merged map mesh
  (`GameHost/map/omeg/omeg00/root/8_root/8_0/8_0Shape`, layer Default, shader `FFXU/Classic/Map`, queue
  2000, bounds 2920×1984×2852). `identify.tsv` has the row.
- **Solo-drawing it reproduces 0 glyph pixels** while the composed bright frame has 4960: the visible
  diamond is drawn **outside the enumerated renderer set** (effect-style overlay). It is **not coplanar
  map geometry**: neither NearFor (own modes only) nor CoplanarBias (map-part renderers only) can touch
  its draw path.
- Glyph world point (-596.09, -301.25, 493.08), **31.0 units** from the owner camera.
- Overhang: every glyph pixel's ray (4960/4960, both trees) misses layer-30 RoomColliders (0 hits) — the
  wall panel has no collider coverage there, so no overhang-vs-wall distance can be measured against
  colliders; the corner overhang is visible in `stills/identify-full.jpg` and `stills/owner-full-end.jpg`.
- The glyph test is calibrated relative (`g ≥ 12, g ≥ r+4, b ≥ g−40, b ≥ r+6`) and holds at both
  brightness regimes (bright peak 4960 px, owner state g 96–192, dim stone r≈g≈b≈46–53 excluded).

## (2) The owner's pose reproduced
Warp omeg00 entrance 2 (devsave 6, `--flicker-warp=omeg00:2 --flicker-mode=owner`), camera posed exactly
from the owner's snapshot (text-only read; the report's saves untouched): eye (-566.6,-292.4,496.8),
rotation (24.2,269.3,0), FovY 0.5419 → 31°, aspect 1.778. 2 passes × 180 frames pan and dolly at 60 fps;
the glyph mask is the bright-phase mask from the settle scan (4960/4961 px).

## (3) Glyph-masked flicker — before/after, and overhang
Flicker = a pixel moving >8/255 between frames, counted **only inside the glyph's own mask** (4960 px)
and, separately, over the whole 192×192 crop around it.

After column (lane tree 7dbea05d9, NearFor + CoplanarBias active; run stamp `20261217-192329-3846199`,
x-left, log-scan clean):

| clip | frames | glyph-mask flicker mean/peak | crop flicker sum (mean/f) | crop peak |
|---|---|---|---|---|
| pan | 2×180 | **0.0 / 0** | 90458 (~251/f) | 6326 |
| dolly | 2×180 | **0.0 / 0** | 407053 (~1131/f) | 12741 |

Pan passes are pixel-deterministic (both sum exactly 45229). The crop shimmer is the dim carved stone
around the decal under camera motion; **zero of its pixels land on the glyph**.

Before column (identical instrument, NearFor reverted to the old fixed own-mode near 0.5, CoplanarBias
stubbed off; throwaway tree decal-flicker-before at 929c7d308; run stamp `20261217-192829-4023763`,
log-scan clean):

| clip | frames | glyph-mask flicker mean/peak | crop flicker sum (mean/f) | crop peak |
|---|---|---|---|---|
| pan | 2×180 | **0.0 / 0** | 90526 (~251/f) | 6329 |
| dolly | 2×180 | **0.0 / 0** | 407124 (~1131/f) | 12752 |

The crop sums differ by 0.08% between trees (the camera path is identical by construction — NearFor only
changed FFXU's own modes, and the owner's snapshot is a game camera, drawn near 1.0 before and after; the
residual is sub-threshold rounding at the crop edges). **Before and after are the same: 0 glyph flicker,
matching crop shimmer** — the honest control the directive asked for.

## (4) Clips
60 fps mp4s of the pan and dolly at the owner pose (after column, round-4 run data):
`.scratch/decal-flicker/clips-after/pan.mp4`, `clips-after/dolly.mp4` (180 frames ≈ 3 s each, 632×632
crops around the glyph; the pan crop is identical in both passes, sum 50034). Stills (round 5):
`owner5/stills/` and `owner5-before/stills/` — `identify-full.jpg` (bright-phase frame), `glyph-mask.png`,
`overhang-mask.png`, `owner-full-end.jpg`, `pulses/{rem1,rem2,cla1,cla2}-00xx.jpg` (all uniformly dark —
the steady-state proof). Round-4 after-column data in `owner3/`.

## (5) Decision on NearFor and CoplanarBias — split both out
The directive: keep them only if they help the green glyph. The glyph cannot be helped by either:
- The glyph is not renderer-set coplanar map geometry ((1)) — CoplanarBias offsets only map part
  renderers, and the glyph's visible pixels are not reproduced by any of them.
- The owner's camera is the game camera, which drew near 1.0 before NearFor too.
- Measured at the true bright-phase mask: 0 glyph-masked flicker at the owner pose before and after over
  720 frames each; and the glow itself is fully static in the steady state in both trees — nothing for
  either change to fix on the glyph, and no animation defect to fix either.

**Split:** NearFor (32b4e0535) and CoplanarBias (2cca9c568 + fix 7fadbe40a) move to a follow-up lane/BACKLOG
— both are class-proven (census, fail-first tests below) but change nothing live on the owner's glyph, and
the bias changes drawing in all 180 ranked-cluster rooms without a live repro. This lane lands the census,
the fail-first tests, and the owner-pose instrument (settle scan + pulse windows). Its live conclusions:
**the owner's glyph flicker does not reproduce in our build at their exact camera** — 0 flicker in the
glyph's own pixels across 1440 measured frames — and if it reappears in the owner's glow-active state,
the place to look is the effect-overlay draw path ((1)), not depth. The glow's one-shot settle fade (0)
is a game-state difference from the owner's scene, not an animation defect: nothing steps, at any speed
or look.

## Cause with numbers (class background, unchanged)
24-bit depth step ≈ z²/(near·2²⁴). omeg00: widest near-wall coplanar gap ≈ 0.0005 units → 1.55 steps at
near 0.5, 3.10 at near 1.0 at 52 m. `.scratch/decal-flicker/steps-table.txt`: census 1e-4 gaps are
0.31–1.15 steps at real distances — no near-plane choice fixes the class; ordered drawing (rank × 1 mm)
does, with 3.10–171 steps of margin everywhere measured.

## Census (all rooms, plane-binned at the fix's quantization: 2 dp canonical normal, 0.1 m offset bucket)
All 224 distinct field-room 3D geometries: **180 rooms carry ranked clusters — planes shared by two or
more distinct game render orders, 25,832 clusters total** (44 rooms have none). Widest intra-cluster
spread 0.0996 units (maca02); omeg00 has 7 clusters, widest spread 0.0383. Per-room output
`census-all.txt`.

## Tests
Fail-first proven (XML `.scratch/decal-flicker/fail-first.xml`): with `Biases` stubbed to zeros,
`EditMode CoplanarBias` ran 11 tests, 8 passed, **3 failed** (`LayersTenToTheMinusFourApartAt52MetresKeepTheirOrder`,
`OppositeNormalsAreOnePlane`, `TheGlyphWallGapIsOneClusterAndKeepsItsOrder`); with the real `Biases`
(7fadbe40a) all 11 pass. Probe-verdict fail-first (a7d8df780, XML `verdict-fail-first.xml`): 4 tests, 3
fail on the old always-PASS verdict. The counted-frames guard caught the probe's real capture bug (only
1 of 360 frames captured; `(_previous,_current)` ping-pong started with `_previous` null) — fixed
89ce36da5. Follow-up fixes 4c3110d9b: `PlaneKey` flips the plane offset with the normal's canonical sign;
`UnsharedPlanesTakeNoBias` uses planes a bucket apart. Green full-union rerun
`coplanar-fail-first.xml`-successor: CoplanarBiasTests 11/11, DecalFlickerVerdictTests 4/4, 0 failed.
Round-5 instrument: both trees PASS (2 clips each), log-scan clean, settle-scan ranges logged in the run
logs; the settle-scan's min–max logging also makes any future dim-phase grab self-diagnosing.
