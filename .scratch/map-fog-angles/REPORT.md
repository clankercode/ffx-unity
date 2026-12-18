ready e5fed438e

# B539 map-fog-angles: report

Owner (build 243, omeg00 orbited): the map's fog of war "only looks okay from the top". Done for every room; nothing
is per room. Lane tip before this report: e5fed438e (ffxu-dev a84597351 merged).

## What changed

- The B501 box (lid + cell walls) is off: `MapRenderer.DrawFogVolume = false`, so it is neither built nor drawn.
- Unexplored geometry stays drawn as **relief under ground mist** (`MapCommon.hlsl`, `MapSurface`/`MapSlab`/`MapWalk`):
  - Unexplored surfaces are a normal-lit teal relief with no texture, hue or baked light. Ink is capped
    (ShapePresence .30-1).
  - A 34-unit ground mist is sampled 3 times along the view ray. It pools in corridors and is a soft curtain at a
    reveal edge seen side-on. Unexplored surfaces get a .30 mist floor; mist over explored ground is capped at .80.
  - In Remastered, a rounded reveal (5 taps) takes away the 40-unit staircase. Classic keeps its crisp cells.
  - A mint frontier band (.62) marks explored-vs-unexplored at every angle, in both looks (Classic takes its own
    bilinear tap). It stays on the ground.
  - Faded far/deep geometry loses its mist with its colour. The explored walk layer sits under the mist.
  - The B397 0.5 s reveal still runs.
- Census (`MapSelfTest`):
  - Leaks and hidden are judged per pixel at its own depth.
  - New: shape kept ≥ .35, and CensusMistBuried (a revealed fragment buried by mist counts as hidden).
  - Poses censused: low (24°), mid (45°), top (88°).
- Dev-only `--map-fog-paint=R` (`MapView.PaintFogForChecks`) for the matrix.
- Map self-tests wait past the title. `--map-jump` asks again while the refusal is temporary (checking, paused, any
  check_gate refusal) and fails at once on a bad target.
- Tests: `MapFogTests` (+49 tests incl. shader-constant pins, census rules, jump-refusal lists pinned to map_jump.rs).
  README (Runtime/Map) updated.

## Evidence

- Design and lead notes: DESIGN.md. The lead approved the direction; no choice gallery.
- Sheets (before/p3/p4, both looks, top/mid/steep/steep-side, omeg00 omeg01 sins02 sins04, incl. the omeg01 Classic
  sliver): `sheets/*-p3.png`, `sheets/*-p4.png`, frontier crops.
- Matrix p4 on x-left, all PASS:
  - 0 leaks, 0 hidden at pitch 24/45/88 in both looks.
  - shapeShare: omeg00 .93-.96, omeg01 .94-.96, sins02 1.00, sins04 .99-1.00.
- Cost (x-left RX 5700 XT, 1080p, vSync off, live frames via `--map-bench`, `--exclusive`, fog on−off, 2 runs each,
  at e5fed438e; table `cost-delta-p5.txt`):
  - GPU mean: −0.025 to +0.028 ms.
  - GPU p95: worst +0.114 (the redraw-every-frame stress phase); room map −0.21/−0.35.
  - No-map noise: p95 ±0.13.
  - Main work and render: ±0.04.
  - Budget +0.15 ms: PASS.
- `tools/unity.sh` build: Succeeded (0 errors).
- EditMode (brief filter, after the merge): 138 tests, 137 pass, 0 fail, 1 skip.
- `check-test-filter.py`: ok.

## Review

Independent Opus-high review (REVIEW.md): "land with follow-ups", no blocking bugs. All 5 findings and the nits are
fixed in a859e2044:
- faded geometry's mist
- the census could not fail
- frontier on walls
- `--map-jump` 60 s wait
- walk layer over the mist

87aef5b4f widens the jump retry to every live-gate refusal; a fade had refused the p4 cost runs.

## Follow-ups (not blocking)

- The B501 volume code is dead but safe. Delete it in a later tidy.
- MapSlab has no census branch (pre-existing): slab-only fog rooms get no census.
- Remastered reveal flash: a cell mid-fade shows the mint band for ~0.5 s. Worth one look in a walking clip (owner
  check).
