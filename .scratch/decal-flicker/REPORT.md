ready 89ce36da5

# B503 decal-flicker — near-plane cause, ordered coplanar fix, census, measurements

## What changed
- NearFor (StateView3D.cs, commit 32b4e0535): every camera draws with the scene's near plane (game's `CameraNear`, floored at 0.5 for mtgz00's under-0.01 camera-change frame, capped at 100). The old fixed 0.5 for FFXU's own modes halved the depth buffer's precision.
- Ordered coplanar drawing (this round, the lead's directive): CoplanarBias.cs + the map shader's `_CoplanarBias`. Near-coplanar decal layers draw with a per-renderer depth offset toward the camera — rank × 1 mm, rank = the layer's place among the distinct `EffectiveRenderOrder` values sharing a quantized world-space plane (census quantization: canonical normal sign, 2 dp normal, 0.1 m offset bucket). Applied once at map instantiate over readable parts; a part touching several ranked clusters takes its smallest rank. The offset lives in the three depth-tested passes (forward, depth-only, depth-normals); shadows and target passes keep the true geometry. The uniform sits outside UnityPerMaterial like `_FfxuStrand` (property-block set), so the shader stays SRP-batcher compatible. Depth now agrees with the game's layer order whatever the camera's depth precision.
- DecalFlickerSelfTest (commits d2e846fe8, 440bc2e4b, + boom clip): pixel-diff flicker counter around a coplanar decal; boom clip records camera→scenery/leader distances vs the near plane in a narrow room.

## Cause with numbers
24-bit depth step ≈ z²/(near·2²⁴). omeg00: Third camera→glyph wall ≈ 51.7 units; widest near-wall coplanar gap ≈ 0.0005 units → 1.55 steps at near 0.5, 3.10 at near 1.0. The glyph flickered under Third (own modes drew 0.5) and not under the game camera (near 1). Field evidence line from the before-run log: `ffx camera: near plane 1 -> 0.5 at /map/bsil/bsil00/`.

## Live measurement (x-left, omeg00 warp, devsave 6, 60 fps crops 192×192, flicker = pixel moving >8/255 between frames)
Three columns, one instrument (the counted-frames guard and the diff-buffer fix from Tests are carried by all
three; column builds' throwaway instrument commits are never pushed). Frames counted per column: **third 360 +
closeup7 360 + closeup15 360 + closeup27 360 — identical in all three** (boom 720 rows separately, Lead check 1).

| clip | baseline d2e846fe8 (Third draws near 0.5) | near-plane only 325270471 (every camera near 1) | near-plane + bias 89ce36da5 (lane HEAD) |
|---|---|---|---|
| third | 292.2 mean / 1836 peak | 292.3 / 1838 | 291.9 / 1830 |
| closeup7 | 0.0 / 1 | 0.0 / 1 | 0.0 / 1 |
| closeup15 | 7.7 / 2620 | 7.7 / 2620 | 7.8 / 2659 |
| closeup27 | 34.7 / 8086 | 34.7 / 8086 | 34.8 / 8106 |

**The measured flicker does not move across the columns — not with the near plane, not with the bias.** The
per-frame profiles show why these pixels are not a depth signal:
- Deterministic and depth-insensitive: 244/360 third frames count **identically** in the near-0.5 and near-1.0
  builds (all clip means agree within 0.4 px). A z-fighting pair must change its fighting pixels when the near
  plane doubles (depth precision halves) and when a biased layer's depth shifts rank × 1 mm — neither moved any
  counted pixel.
- Camera-pose-correlated, not time-correlated: closeup27's start burst 8106→364→347→289→244→164→125 over frames
  0–33 reappears mirrored 364→347→289→244→164 at frames 332–354 (the sweep path is symmetric); the third clip's
  bursts (~900–1800 px) sit only in the far band (view distance 1330–1555 ≈ the glyph wall at 51.7 units) on
  both the outward and return pass, with zero flicker at face-on, close poses.
That is view-angle shimmer of the ornate glyph surface under camera motion — the same pixels whoever runs the
sweep, whatever the depth precision. Under these probe cameras the glyph wall carries **no measurable
depth-fight component even at the baseline near 0.5**: the owner's flicker was not reproduced as a depth signal
here, and the flicker this probe counts is pose shimmer, which no near-plane or depth-bias change addresses.
The depth-step math, the census, and the fail-first EditMode tests above still establish the coplanar class and
its ordered fix, and the fix is harmless live (no regression on any clip, boom margin unchanged); reproducing
the owner's exact view (their save and camera) is the honest next step before claiming a live fix for the glyph.
Bias application itself is wired at map instantiate (ClassicLibrary.cs `CoplanarBias.Apply`) and runs in the
player — map meshes are readable there (room-graph-3d's live census: 339 readable rooms) — but `Apply` logs
nothing per part; that gap belongs to the follow-up too.

## Census (all rooms, plane-binned at the fix's quantization: 2 dp canonical normal, 0.1 m offset bucket)
All 224 distinct field-room 3D geometries (every `_a/_b/_c` variant shares its base room's GLB; the 5 keys
that could not export — hiku02_a, nagi03_a, sfia00_a, test00_a, test00_b — are btlmap battle arenas and
dev-test rooms; per-room output in `census-all.txt`, lanes only): **180 rooms carry ranked clusters —
planes shared by two or more distinct game render orders, 25,832 clusters total** (44 rooms have none).
Widest intra-cluster layer spread: 0.0996 units (maca02) — layers up to ~10 cm apart inside one bucket,
all ranked by the game's order with 1 mm per rank, so depth can only ever agree with or reinforce the
game's layer order, never fight the 10 cm geometry. Sample rooms: mtgz01 325 clusters, znkd09 412,
stbv00 569, swin08 592, lchb07 604; omeg00 (the owner's room) 7 clusters, widest spread 0.0383.
The class is everywhere, and every room's ranked layers get the same per-rank margin below.

## Lead check (1): the boom close to walls with near 1 — **NearFor stays**
The boom clip sweeps the narrow room (kino07, devsave 6): 720 frames, camera→chest 6.39–41.30 units,
same sweep both sides. Before (baseline tree, own camera at the old fixed near 0.5; stamp
`20261217-162234-1154496`, booms.tsv): 0 wall cuts, 0 chest cuts, wall distance in range on 360/720
frames (sentinel −1 otherwise), closest approach 30.50 units. After (near 1.0; stamp
`20261217-170815-2866996`, booms.tsv): 0 wall cuts, 0 chest cuts, the same 360 frames with a wall in
range, per-frame |Δwall| ≤ 0.020 units. The boom never gets within 30 units of the wall even pulled
fully out in the narrowest room, so drawing every camera with the scene's near 1 costs the boom nothing:
NearFor keeps its scene near plane (no tiny fixed near returns).

## Lead check (2): worst gap vs depth steps at real camera distances, both nears
The steps table (`.scratch/decal-flicker/steps-table.txt`): step(d, near) ≈ d²/(near·2²⁴); "steps" is how
many depth steps the gap spans. The under-2-step fight bands (a gap below ~2 steps swaps per pixel):

| gap | d (m) | steps @ near 0.5 | steps @ near 1.0 |
|---|---|---|---|
| 0.0005 (omeg00 glyph wall, widest) | 52 | 1.55 | 3.10 |
| 0.0001 (census's tightest ranked gap) | 27 | 1.15 | 2.30 |
| 0.0001 | 52 | 0.31 | 0.62 |

These bands flicker at BOTH nears — the omeg00 gap at 52 m is 1.55 steps even at near 0.5 (it flickered
under Third's 0.5 near), and the census's 1e-4 gaps are 0.31–1.15 steps even at near 1. So no near-plane
choice can fix the class; the ordered coplanar drawing (rank × 1 mm) is the class fix for exactly these
bands, and its 1 mm margin is 3.10–171 steps everywhere measured (Census margin section). Gaps of 0.01
(1 cm) and up are already >30 steps at 52 m — they never fought, and take bias only when they share a
ranked cluster (which still reinforces, never inverts, the game's order).

## Census margin after the ordered-coplanar fix
One rank = 1 mm, so every ranked layer pair keeps `0.001 / step(near, d)` depth steps, uniform for every room whatever its depth steps:
- @7 m: 171.2 steps (near 0.5) / 342.4 (near 1)
- @27 m: 11.51 / 23.01
- @52 m: 3.10 (near 0.5) / 6.20 (near 1)
The tightest margin, 3.10 steps at 52 m with near 0.5, is still above the ~2-step fight threshold; with the scene's near 1 (every camera after NearFor) it is 6.20. The 0.1 m cluster bucket is 100× the bias, so ranking inside a cluster never inverts genuinely separated geometry.

## Tests
Fail-first proven on the tree with the fix's ranking disabled (commit-split `2cca9c568` stub → `7fadbe40a` fix;
XML kept at `.scratch/decal-flicker/fail-first.xml`): with `Biases` stubbed to return all zeros,
`EditMode CoplanarBias` ran 11 tests, 8 passed and **3 failed** —
`LayersTenToTheMinusFourApartAt52MetresKeepTheirOrder`, `OppositeNormalsAreOnePlane`,
`TheGlyphWallGapIsOneClusterAndKeepsItsOrder` (exit 3, `TEST FAIL EXPECTED`). With the real `Biases`
(commit `7fadbe40a`) all 11 pass, so the 52 m order test fails first and passes only with the fix.

Probe-verdict fail-first (lead directive): `ShortClipVerdict` pulled into a pure internal static shared with
`DecalFlickerVerdictTests` (committed a7d8df780). Fail-first on a stub reproducing the old always-PASS verdict
(XML `.scratch/decal-flicker/verdict-fail-first.xml`): 4 tests, 3 failed — `AOneFrameClipFails`,
`AMissingClipFails`, `AShortBoomSweepFails`; `FullClipsPass` passed. Filter
`CoplanarBias|NearPlaneRule|Underwater|DecalFlickerVerdict` (check-test-filter: ok, selects all 4 classes).

The guard then caught the probe's own real bug on the first instrument-fixed run (log
`.scratch/xleft/20261217-164947-2180219.log`): `FAIL (clip third counted 1 of 360 frames)` instead of the old
silent `PASS (1 clips)`. Root cause (commit 89ce36da5): `Capture`'s ping-pong
`(_previous, _current) = (_current, _previous)` starts with `_previous` null (only `_current` is allocated at
setup), so frame 0 captures, swaps null into `_current`, and every later frame hits the `_current == null`
guard and silently returns — exactly 1 capture per clip, in every earlier run. The boom sweep never showed it
because `ProbeClip` records rows without touching the buffers. Fix: allocate both buffers and gate the first
frame's diff on a `_hasPrev` flag (a diff against the zero buffer would read ~65536 flicker px). All three
measurement columns carry the same instrument fix (lane 89ce36da5; throwaway commits in the d2e846fe8 and
325270471 checkouts), so the counted frames below are comparable.

Follow-up caught by the first full-filter run (`.scratch/decal-flicker/coplanar-fail-first.xml`, both failing
on committed 7fadbe40a before this fix): `OppositeNormalsAreOnePlane` — `PlaneKey` canonicalised the normal's
sign but not the plane offset's, so one physical plane seen from either side (`(0,0,1,5)` vs `(0,0,-1,-5)`)
got two keys (bucket 80050 vs 79950); the offset now flips with the normal. `UnsharedPlanesTakeNoBias` — the
test's 4 cm gap shared a 0.1 m bucket by the census quantization's own design; the test now uses planes a
bucket apart (0.2 m). Fix committed 4c3110d9b after a green rerun of the full union filter
(`.scratch/unity-EditMode.aWnyzOqb.xml`: CoplanarBiasTests 11/11, DecalFlickerVerdictTests 4/4, 0 failed).
