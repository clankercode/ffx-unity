review hair-roots: land with follow-ups
f6325bf9

# B198 hair-roots: independent review (Opus, high)

Reviewed `git diff ffxu-dev...lane/hair-roots` (lane code 8b498718, report e7d7454e), then merged ffxu-dev
(7cc003eb, later 92c65741 as c9a676b7, bringing B200). Three review fixes, each its own commit with a test or a live check.

## Findings and fixes

### 1. Strands torn apart at hair material seams (fixed, 5e79efcb)

`PartyHairMeshPrep.AnalyzeStrands` (`unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairMeshPrep.cs:382`)
built the welded strand graph one candidate submesh at a time. A card that crosses two hair materials
(Tidus c001 has 3 hair submeshes, HD Wakka c105 has 3, Tidus c101 3, Yuna c102 2, Rikku c107 2) was split at
the material seam: one side got a root (weight 0) on the seam, the other side kept its geodesic distance, so two
vertices at the same position got different weights and the shader pulls them apart (a visible tear / a card
hanging off the scalp). `ComputeDisplacementRootPinFactors` (`PartyHairMeshPrep.cs:964`, used by
`HighDetailClothRetarget.ApplyDisplacementUvs`) had the same per-submesh loop.

Measured on the 14 real GLBs (coincident hair vertices, |weight difference| > 0.02):

| model | before (lane 8b498718) | after (5e79efcb) |
|---|---:|---:|
| c001 Tidus | 1,124 (1.00 vs 0.00) | 0 |
| c105 Wakka HD | 840 (0.12 vs 1.00) | 0 |
| other 12 | 0 | 0 |

The old height-based weights (before the lane) had 0 such pairs, so this was new with the lane.

Fix: one welded graph over all qualifying hair submeshes (per-submesh head-vertex gate kept), the strand keeps
the submesh of its first vertex for reporting, and `Prepare` now marks every candidate submesh that holds a
weighted vertex as active (`PartyHairMeshPrep.cs:244`), so the runtime binds the displacement block to all of
them. `ComputeDisplacementRootPinFactors` uses one union graph the same way. Strand counts change because a
seam-crossing strand now counts once (Tidus 178 → 94, c105 71 → 10). Every scalp root still has weight 0 and
tips still reach 1.0 on all 14 models.

Test: `HairLaneTests.PartyHairStrandSplitAcrossTwoHairMaterialsKeepsItsMaterialSeamClosed`
(`unity/FFXUnity/Assets/FFXU/Tests/EditMode/HairLaneTests.cs:403`): one hair sheet split across two materials
with a duplicated seam row: root 0, seam gap 0.0000 (< 1e-4), seam weight 0.160, far tip 1.000, both
submeshes active. Red check: with the lane's 8b498718 `PartyHairMeshPrep.cs` the test fails (1 total, 0 passed, 1 failed) on
`both copies of a material-seam vertex must carry the same weight`, gap 0.720.

### 2. Self-test sampled before field hair was bound (fixed, 4bc57498)

`PartyHairRootsSelfTest` (`unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairSelfTest.cs`) looked for the
clip target once, right after the room settled, and started the first sample phase at once. Field models (and
swapped HD models) bind their hair driver a moment later, so every field clip logged
`clip target 'c00x' not found with HairInfo` and the first field phase failed with
`0 party hair actors sampled` (kino07 devsave 44, HD kami01 devsave 52). The lane's report has no field clips for
this reason. Now both wait up to `ClipTargetWaitSeconds` (10 s) for a bound party hair actor. Checked live
(runs below).

### 3. Field clip lost a walking character (fixed, f6325bf9)

`CaptureCloseUpClip` (`PartyHairSelfTest.cs`) aimed the close-up once; Yuna walks on kino07, so the clip showed
only the sea after a few frames. The close-up now follows the head on every captured frame (fixed view
direction, takes effect from the next rendered frame). Self-test only, no player change. Rerun: Yuna kino07,
Wakka luca01 ×4 and HD c107 kami01 all PASS with 180 frames each, character in frame from frame 1.

## What the pictures and clips showed

Evidence in `.scratch/hair-roots/review/clips/` (mp4 at 60 fps + 3×2 contact sheets, one frame per 0.5 s):

- `rikku-battle-remastered.mp4`, `rikku-sheet.png`, `rikku-fringe-f40-f130.png` (devsave 52 battle, ×1):
  Rikku's fringe and ponytail roots stay on the scalp; tips sway; no split along a card between frames 40 and 130.
- `yuna-kino07-remastered.mp4`, `yuna-sheet.png` (devsave 44, kino07, after fix 3): Yuna walks, the long hair
  trails and its side tips move; the crown stays on the head, no gap at the parting.
- `wakka-field-x4-remastered.mp4`, `wakka-sheet.png` (luca01 ×4): the pompadour holds at the bandana line, the
  top flicks only slightly (tip 0.0144-0.16), no stretch over the bandana. (`wakka-field-remastered.mp4` is the
  ×1 run.) Frame 0 is the room fade.
- `c107-field-remastered.mp4`, `c107-sheet.png` (HD field models on, kami01): HD Rikku fringe fixed at the
  hairline while the crown strands move; no torn strands.

Live self-test numbers (root = max root offset, limit 0.002):

- Battle (Tidus/Yuna/Rikku), both looks, ×1/×2/×4: root 0; Rikku tip 0.25; Classic no motion.
- kino07 Yuna Remastered ×1/×2/×4: root 0, tip up to 0.40 (passes after fix 2; failed with 0 actors before).
- luca01 Wakka Remastered ×1/×2/×4 and Classic ×1: root 0. Classic ×2/×4 sampled 0 actors because the devsave's
  story script moved the party to luca06 during the run (room change in the test setup, not a hair fault).
- HD kami01 (`--high-detail-field-models=on`): c101/c102/c103/c104/c107 root 0, tips 0.04-0.16; c106 fails
  (follow-up 1).

## Checks

- `tools/unity.sh check`: FFXU compile ok (after each fix).
- `tools/unity.sh test EditMode "Hair|ModelDetail|Cloth|HdFaces|Anim"`:
  - lane head without the census folder: 82 total, 77 passed, 0 failed, 5 skipped (census tests skip);
  - with `FFXU_HD_CENSUS_DIR` (the 14 GLBs imported into `.scratch`, deleted after), on f6325bf9's code (merged
    ffxu-dev 92c65741): 83 total, 83 passed, 0 failed, including `AllFourteenPartyModelsPinEveryStrandRootOnRealGlbs`
    and the new seam test (an earlier 84 count included a review-only diagnostic test, removed).
- `tools/xleft.sh sweep 7 15 27` (x-left, 9fd8945b): 3/3 PASS, 3 exact map/update matches, mean RGB difference
  9.472 / 6.897 / 6.68 (0–255, within 12).
- Prep time per model (EditMode, second run, after warm-up): 1–27 ms; the biggest are c102 Yuna HD 27.1 ms,
  c101 Tidus HD 18.8 ms, c107 11.6 ms; c001 Tidus (94 strands, 3,851 weighted verts) under 10 ms.
- Cost (x-left `--exclusive`, `--devsave=52 --battle=34,0,0 --party=06000102030405ff --selftest-hair-cost=8`,
  1861×1024 Vulkan, Rikku/Tidus/Yuna, mean (p95)):

| phase | main-thread work | render thread | GPU |
|---|---|---|---|
| off-1 | 2.50 (4.83) | 1.33 (1.69) | 2.81 (3.16) |
| on-1 | 2.57 (4.91) | 1.34 (1.74) | 2.85 (3.17) |
| off-2 | 2.54 (4.87) | 1.34 (1.70) | 2.81 (3.16) |
| on-2 | 2.73 (5.13) | 1.29 (1.69) | 2.81 (3.18) |

  Hair on costs +0.07–0.19 ms main work mean, render and GPU flat; frame gap 4.14–4.22 ms (p95 5.69–5.84).
  GPU during the run: others 0.5% on average (1.0% at most), GPU busy 51%, box CPU 25% on average.

## Other review questions

- **Thresholds.** `WeldTol` 0.002, `OpaqueGridCell` 0.25, `ExactScalpEps` 0.025 and `RefStrandGeoLen` 0.75 are
  named constants (`PartyHairMeshPrep.cs:80-83`) with a comment only on `WeldTol`. The 0.16 bin width
  (`:862`), `maxScalpDist: 0.16f` (`:584`), the 0.50 ramp (`rampGeo`, a local const at `:962`), the root-end
  band `Clamp(h * 0.15, 0.04, 0.16)` (`:605`) and many head-frame literals (0.08 min strand length, 0.80 tip cut,
  2.3 / 3.2 / 4.6 heights, 0.35 / 0.45 / 0.18) are inline. Follow-up.
- **Wakka bandana rule.** Gated by `PartyHairProfile.UprightCrown` (`:556`, `:615`), which only Wakka's profile
  sets, not a model id. Models without a party hair profile (aeons, guests, mod models) get no hair weights at
  all, so the rule can't misfire on them.
- **Fallbacks.** The root-end band is always added, so a strand never has no root; strands that are too small
  or too short (< 0.08 geodesic) keep weight 0 (rigid with the head, never fully free); no opaque scalp nearby
  only removes the contact roots (bone seams, fans, bins and the end band remain). A strand that is one huge
  welded component still gets the end band plus every contact; tip weight is `t² × clamp01(maxGeo / 0.75)`, so
  never all-zero unless the strand is under 0.08 long.
- **Main thread.** Prep runs once per mesh on the main thread when a model is applied
  (`ClassicLibrary.GetOrCreateHairWeighted`, `ClassicLibrary.cs:508`), cached per source mesh and destroyed in
  `Dispose`. No per-frame Dijkstra or hashing; nothing kept across loads beyond the cached mesh. Up to 27 ms at
  load for an HD model: a load hitch, follow-up (move to the worker that already does smooth hands).
- **IL2CPP.** Plain C# arrays, lists and dictionaries; no reflection, emit or dynamic.
- **Self-test in players.** `PartyHairRootsSelfTest` installs only with `--selftest-hair-roots` /
  `--selftest-hair-cost`; the GLB loader `LoadGlbPrimaryMeshForTest` is inside `#if UNITY_EDITOR`, so players
  don't carry it (the player build compiles without Newtonsoft use outside it).

## Owner-check text

B198 hair-roots: in a battle with Rikku, Tidus and Yuna (Moonflow north bank genk16_a is the owner's case),
watch the hair at the hairline in Remastered: the roots stay on the scalp (Rikku's fringe no longer bobs at
its base), no card splits or hangs off along a line in the hair, and the tips still sway. At ×2 and ×4 the
same. F7 Classic: no hair motion at all. In the field, Yuna's hair still trails behind her when she runs, and
Wakka's pompadour stays steady at ×4.

## Follow-ups

1. **HD Lulu c106 root weight in the player.** Live on HD kami01 (`--high-detail-field-models=on`), one c106
   root vertex has weight 0.274 (`maxRootW=0.2741`, `maxRootOff=0.0215` at ×4 Remastered; 0.002 is the
   self-test limit). Already present at the lane's 8b498718 (its own run at 05:20 logs `maxRootW=0.2741`; the
   report quotes only the offset). Not reproducible on the raw c106 GLB (398 root verts, all 0), so it comes
   from the in-game mesh chain (retarget + SmoothHands + SwappedCloth: 406 root verts). Not a regression of these fixes; the owner's battle case doesn't use c106.
2. **Scalp contact is measured to opaque vertices, not the surface** (`ExactScalpEps` 0.025 to the nearest
   opaque vertex in the spatial hash). A hairline that runs between sparse scalp vertices misses contact and
   relies on bins and the end band; found while building the seam test (interpolated hair columns needed
   matching scalp vertices). Point-to-triangle distance would be general.
3. **Near-coincident pairs.** Hair vertices within 0.01 of each other with weight difference > 0.3 that are new
   with the lane: c001 12, c102 28, c103 4, c107 1 (old weights: 0). Separate cards close together, likely fine,
   but worth a look in a close-up.
4. **Prep on the main thread** (up to 27 ms per HD model, 1–10 ms for battle models) at model load: move into
   the existing worker step.
5. **Inline thresholds** (see above): name them with reasons.
6. **B194 hd-sleeves overlap.** `lane/hd-sleeves` has no commits yet. This lane changes
   `HighDetailClothRetarget.ApplyDisplacementUvs` (`HighDetailClothRetarget.cs:441-483`: per-bone pin cache,
   `bestMask *= rootPinFactors[vi]`); B194 will likely edit the same function: merge with both sides.
7. **Lulu c006 front strand tip weight 0** in the census and `c006 → c106` displacement `maxTipMask` 0: no motion
   on that target. Small strands below 0.08 geodesic stay rigid by design; check it is what the owner wants.
8. **Self-test field timing** (fixed here for the hair self-test): other field self-tests that sample party
   models right after `Settled()` may share it.
