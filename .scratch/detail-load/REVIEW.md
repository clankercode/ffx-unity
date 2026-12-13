land with follow-ups
reviewed head ca9e19197

# B258 detail-load: review and fix (Opus, high)

Lane head: 7d4d093e5 (agy Gemini 4 Neon; main commit 5bfe97368).
Review commits:
- ead516a13: two fixes and two tests;
- 8f5c0b273: test update;
- ca9e19197: merge of ffxu-dev 07441da7d..dc0bac04d, clean; that range touches no detail code.

## Findings and fixes

### A. Fixed (ead516a13): a kept variant was never stamped, so NeedsSync stayed true for good

`ClassicLibrary.ApplyInstanceMeshes` returned early when the instance already had the wanted variant and nothing
pending. That early return skipped `StampDetailState()`. After an F7 press or any settings revision that keeps the
same variant (the look or the settings rev moves), `StageDetailSync.NeedsSync` stayed true forever. Every stage
(picker, loading model, spoils, enemy preview) then called Sync every frame. The picker's `matchesAtlas` could also
never become true after such a change.

Fix: stamp in the early return. Test `HairColdPrepTests.ASettingsChangeThatKeepsTheVariantIsSyncedOnce` (c002):
NotifyChanged → NeedsSync true → Sync reports ready, not swapped, draws kept → NeedsSync false. It failed before the
fix (test-red.xml) and passes after.

### B. Fixed (ead516a13 + 8f5c0b273): the "nothing to change" key had no drape in it

`_garmentNoChange` was keyed `(Mesh, Swapped)`. `GarmentSkin.Hang` reads vertex positions, and the hair drape
(`DrapeStrips`) rotates those positions on draped variants. `FinishHairJob` also cached `base → base` after a drape.
So "nothing to change" learned on an undraped variant could skip the hang on a draped one, or the reverse.

Fix: the key is now `(Mesh, Draped, Swapped)`. StartHairJob and FinishHairJob use the variant's real drape. The
plain `(base,false,false)` entry and `_garmentMeshes[base]=base` are only written when the plan had no strips and no
UV2.

Test `HairColdPrepTests.ADrapedVariantHangsItsGarmentsAfterAnUndrapedOne` (c001-c007) compares the worker path with
the sync path using `SameLook`, with at least 3 garments compared. The bug is latent: this test passes even without
the fix, because the census models' garment pins don't move under the drape. The lane's
`ClothGarmentTests.NothingToChangeModelsCacheNoOpAndSkipSubsequentPasses` asserted the old, wrong key (a draped variant
skipping its hang). 8f5c0b273 rewrote it:
- the draped variant shows 0 main-thread garment ms and at least one draped no-change entry;
- a second draped variant shows 0 main-thread and 0 worker garment ms.

### Checked, no change needed

**Threads.**
- The capture (`MeshArrays.Capture`, `SurfaceBinding`) runs on the main thread and copies every array. The worker
  runs only `Hang` on those copies.
- `Mesh`/`Object.Instantiate`/renderer work happens after the await, on the main thread.
- Cancel uses `_assetCancel`, which `Dispose` cancels. A disposed instance or an F7 switch mid-job drops the result.
  A worker exception logs once and keeps the source mesh.
- No Unity API is called off the main thread.

**Same look.**
- `NonHairModelGarmentRunsOffTheMainThreadAndMatchesSync` compares worker and sync output on real models (census dir)
  through `SameLook`, using the shared mesh tolerance.
- Head and ffxu-dev (build 151) close-ups of c004 Kimahri and c002 Yuna on devsave 52, high detail:
  - front/back at 2 and 4 seconds;
  - 0.3-2.6% of pixels differ by >16/255, all from pose/time phase;
  - side-by-side crops look the same (loincloth, sleeves, hair).
- The lane's walking pictures also show the full-detail garments.

**Dropped arrays.**
- `PreparedVariantDropsArrays…` checks a second instance of the same variant after the trim against the sync path,
  and a reflection scan finds no kept vertex arrays.
- An F7 switch back and a re-drape rebuild from the source mesh. `DisposeHair` only destroys meshes.
- The cloth and census tests pass (below).
- Two of the same model: covered by that second-instance test. The live picker (7 members, each a separate
  ClassicLibrary instance next to the field's own actors) draws correctly in both looks.

**StageDetailSync.**
- Idle cost is a few static reads with no allocation.
- Every viewer that shows a `ClassicLibrary` instance calls it: picker instance/weapon/armour, loading model and
  spare, spoils, `EnemyModelPreview`, StateView3D re-attach.
- `BattlePortraits` draws the world's own actors.
- NeedsSync gates every call, so no stage syncs twice.
- `EnemyModelPreview` is right to have it: it shows ClassicLibrary instances.

**Load measure (devsave 52 hair-cost, x-left, --exclusive, 3 runs each).**

| | head 8f5c0b273 | base build 151 (07441da7d) |
|---|---|---|
| worst hair frame, main thread | 10.24 / 9.25 / 2.72 ms | 3.80 / 9.18 / 12.20 ms |
| hair-frame sum | 57.0 / 62.9 / 49.5 ms (mean 56.5) | 47.6 / 57.8 / 67.8 ms (mean 57.7) |
| allocated during reads | 42.5 / 36.4 / 30.6 MB (mean 36.5) | 35.2 / 36.8 / 39.3 MB (mean 37.1) |
| allocated during writes | 21.8 / 16.0 / 14.6 MB (mean 17.5) | 20.5 / 15.2 / 19.2 MB (mean 18.3) |
| job upload sum | 36.9 / 32.4 / 31.4 ms | 28.7 / 28.3 / 32.9 ms |

- The per-frame GC counter reads 0 B in both builds.
- The `(gc)` tags land in instantiate/boneWeights in both builds.
- The lane's 3.669 → 6.033 ms was one run each. The worst frame moves with GC timing on both sides.

Conclusion: main-thread work and allocation are flat, and the lane added no allocation, so nothing to fix.

## Checks

- `tools/unity.sh check`: "FFXU compile ok" on 8f5c0b273 and on the merge ca9e19197.
- `tools/unity.sh test EditMode "Cloth|Hair|ModelDetail|PartyPicker|Spoils|Loading"` with
  FFXU_HD_CENSUS_DIR=…/landed/hd-sleeves/cache/chr:
  - 331/331 passed on ca9e19197 (test-4.xml);
  - on 8f5c0b273: 330 passed, 0 failed, 1 inconclusive (`PlayerLayoutCensusOnTheRealPartyModelsPinsWhatShips`, seen
    before).
- Build linux64: Succeeded (0 errors) on 8f5c0b273 and on ca9e19197.
- Live on x-left from the reviewed player. The sha was checked from the log's `ffx: build` line.
  - devsave 52, Remastered, high detail, look-switch-mesh (8f5c0b273):
    - PASS, switches=36, framesAudited=65, badSkin/badCloth/badFoliage/badVisual 0;
    - log-scan 0 exceptions;
    - hair prep per frame ≤ 4.2 ms main, gc 0 B.
  - Pose/walk close-ups c004/c002 (8f5c0b273): PASS, pictures compared with build 151 (above).
  - devsave 109 party picker (--picker-garments): PASS on 8f5c0b273 and twice on ca9e19197. Pictures in both looks
    show all 7 with garments. First-open worst main-thread work:

    | build | first-open worst (picker's own) |
    |---|---|
    | head | 29.9 (3.0), 38.6 (3.8), 30.8 (2.9) ms |
    | build 151 | 37.8 (3.8), 39.4 (4.1), 32.5 (3.1) ms |

    There is no regression; ~50 KB gc in both builds.
- `xleft.sh sweep 7 15 27` on ca9e19197: 3/3 PASS, 3 exact map/update matches, worst mean RGB 9.3/255.
- Clean:
  - x-left detail-load-review removed (530 MB);
  - x-boss had nothing;
  - the old /data/shared/ffxu-runs/detail-load is gone on both boxes.

Evidence: .scratch/detail-load/review/ (logs, test XML, shots/, gcsum.py, hc.sh, picker.sh, shots.sh).

## Follow-ups

1. The job upload sum looks a few ms higher on head (mean ~33.6 vs ~30.0 ms over the whole load, spread across
   frames). That is within run-to-run noise, but worth watching in the next hair-cost measure.
2. The drape-key case (B) has no model that shows it today. A synthetic test with a pinned vertex that the drape moves
   would pin the fix to a red test.
3. `PlayerLayoutCensusOnTheRealPartyModelsPinsWhatShips` is sometimes Inconclusive (census timing). This is old and
   not from this lane.
