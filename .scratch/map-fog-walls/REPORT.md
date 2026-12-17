# B501 map-fog-walls — REPORT (round 6, the fix)

## Owner's two regressions (from the send-back)

1. "The revealed part of the room is gone or moved."
2. "The fog no longer looks like fog." (flat near-black slab)

## Root cause (settled)

The fog volume's ground lookup derived the pixel NDC from `TransformWorldToHClip`
in the **vertex** shader. The offscreen fog pass sets the RAW projection as
`UNITY_MATRIX_VP`, but the rasterizer places pixels with the GPU projection
(render-target y-flip, Vulkan) — `GL.GetGPUProjectionMatrix`'s flip. So every
wall fragment sampled the ground of the **mirrored** pixel: walls drew with the
wrong cell's reveal state. That produced both owner symptoms at once — revealed
cells covered by a flat slab (their wall never discarded) and the fog losing its
per-cell structure.

## The fix (commit 5de6dff40)

`MapFog.shader`: the fragment computes its NDC from `SV_POSITION` through the
shared `_MapViewport` — the **exact pixel formula the census uses** — and does
the ground lookup there. `MapRenderer.cs` gains `FogGroundNdc` /
`FogGroundPoint` / `PlaneToClip`; `MapSelfTest.cs` (the census) now calls the
same shared functions, so census and shader cannot drift.

## Headless proof (red on old, green on fix)

Per the lead's directive the NDC/ground math lives in pure C# and is pinned by
`FogGroundMathContractHeadless` (runs under `-nographics`, 4 parts: formula
equality against the census expression; ground round-trip through
`PlaneToClip(vp).inverse`; the y-mirror case itself — a ground point the GPU
places at pixel ndc g carries raw ndc (g.x, −g.y), the old vertex-shader input,
and the mirrored ndc must select a DIFFERENT ground point; shader-source
contract: must read `i.clip.x/y - _MapViewport.x/y`, must not contain
`noperspective` or `o.ndc`). The GPU test `FogVolumeGroundNdcMatchesTheCensusPixelFormula`
stays as a live diag check (Ignores under -nographics).

- RED: old shader (`git show 6d328c16a:.../MapFog.shader`) fails the mirror
  contract (round-5 failure reproduced by formula).
- GREEN: chain-fix6 — EditMode **37 total / 36 passed / 0 failed / 1 skipped**
  (the GPU test, ignored headless), build `Succeeded (0 errors)`.

## Census (ready bar: both directions 0 at pitch 24 and 88, both looks)

Before (e699321bd, the send-back state): **share=1.000000 on all 12 cells** —
every revealed ground pixel covered by a wall. That is owner complaint #1 in
numbers.

After (5de6dff40 build, rundirs 063505-300699 omeg01 / 063530-318205 sins02 /
064238-594118 omeg00):

| map | rem 24 | rem 88 | cla 24 | cla 88 |
|---|---|---|---|---|
| omeg00 | 0/0 | 0/0 | 0/0 | 0/0 |
| omeg01 | 0/0 | 0/0 | 0/0 | **leaks=6 share=1.2e-5 / hidden=0** |
| sins02 | 0/0 | 0/0 | 0/0 | 0/0 |

23 of 24 cells at 0/0. The one exception, flagged openly: **omeg01 classic-88
shows exactly 6 red texels** — mask coords (442,601)(443,601)(442,602)(441,603)
(441,604)(439,608) — a 1-px sliver on the diagonal staircase edge of a revealed
cell boundary: the census's bilinear ground sample tips "revealed" while the
fog's reveal sample tips "unrevealed", so the wall covers a 1-px staircase step.
Deterministic across two runs (rerun reproduced it identically). share =
0.000012. Invisible at owner poses — the classic-88 pose-still zoom shows a
clean diagonal boundary (zoom evidence `after7-omeg01/omeg01-cla88-leak-zoom.png`
+ `omeg01-cla88-still-zoom.png`). Decision taken in-lane: not chased with a
discard-threshold change, because loosening the threshold is what produced
complaint #2 last round; the lead should decide accept vs tweak.

## The picture (decisive rule: judge from the frame)

Before/after stills for omeg00, omeg01, sins02 — all 5 poses × 2 looks — in
`pictures/before/<map>/` and `pictures/after7-<map>/` (before build = e699321bd,
rundirs 064523-691159 / 064553-711044 / 064615-725895; the before census lines
survived and read share=1.000000 on all cells).

- **omeg01 classic top, the decisive pair** (`zoom2-cla-top.png` before vs
  after): before = featureless flat slab over the whole corridor under YOU;
  after = the revealed corridor reads as a dark smooth band running from under
  the YOU marker, a teal wall standing at the unrevealed boundary on the left,
  cloudy fog texture everywhere else. Both owner complaints visible as fixed in
  one pair.
- **omeg00 remastered top** (`zoom2-rem-top.png`): the reveal reads as a dark
  smooth-edged blob (the Omega Ruins interior showing through the discarded
  wall) surrounded by cloudy fog noise; census hidden=0 corroborates.
- **sins02 remastered top** (`BA4-rem-top.png`): sins02's walked reveal is
  small (~27×47 px at still scale); before shows noise, after a small darker
  smooth-edged patch. Subtle but present; census 0/0×4 carries the direction.
- **Fog look**: every unrevealed area shows the cloudy per-cell noise in both
  looks at all poses — no flat slab anywhere in the fetched stills.

Cross→still mapping verified by compositing `classic-88-cross.png` over the
after still (`overlay-omeg01-cla-top.png`): the red corridor lands exactly on
the YOU marker.

## State

- Branch `lane/map-fog-walls` head = 5de6dff40, tree clean, worktree rebuilt
  from the lane head and re-synced to x-left (back-chain `BACK-CHAIN-OK`,
  build `Succeeded (0 errors)`).
- omeg00 flake note: one census run loaded the wrong room (devsave 105 ate the
  map-jump → hiku08); rerun alone was clean 0/0×4. Standing rule applied.
- BACKLOG (unchanged): booster-tap follow-up.
