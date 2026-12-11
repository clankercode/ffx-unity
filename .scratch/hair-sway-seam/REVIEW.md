review hair-sway-seam: land with follow-ups
reviewed head c1d856e28

Review of c1d856e28 (ffxu-dev 7451817fe, not moved): six fix commits, the last a7e56b8d9. The player, the runs and the
sweep below are from a7e56b8d9. No picture was opened; the look and the radius 0.10 are the lead's (LEAD-READING.md) and
were not reopened.

## Findings and fixes

1. **The census read 1-6 of a model's primitives, and its rule about shared hair materials held on nothing** (certain,
   test only). `MaterialIndicesOf` stopped at the first `]` inside a primitive's `extras`, so 12 of the 14 models listed
   too few primitives (c001: 1 of 13) and "an HD model's hair material is drawn by another submesh too" was checked on
   nothing. e8db7ef39: the walker skips strings and counts brackets (`Tests/EditMode/HairStackTests.cs:694`). The
   census now asserts the primitive count (`:626`), that no vertex of any model weighs more with the field than
   without, per vertex (`:663`; the lane compared only a model's greatest weight), and the three real cases
   (`:482`: standard Tidus material 0 on submesh 4, Auron material 1 on submeshes 1 and 16, Lulu material 1 on
   submesh 1). New test `AnUprightCardNeitherHoldsNorIsHeld` (`:399`): an upright card beside a hanging one is not
   in the field and holds nothing.
2. **`MaterialFor` built a hair-only card without the shadow it receives** (latent). The lane put the caster rule inside
   the card state, so a hair material made after the analysis would differ from `MarkHairMaterials` and `HairCopy`,
   which keep the receiving state and drop the caster alone. Unreachable today: the materials are built before the
   analysis. 9fe2fc050: `Runtime/ClassicLibrary.cs:383` keeps the card state, `:385` drops the caster. The same
   commit removes `Asset.HairMaterialsOf`, left without a caller by the lane's 5318deda2, and its test.
3. **`--pose-warp` never let the watch start** (dev tooling; found by a live run). `_warping` was set and never
   cleared, so once the jump had arrived the update returned early for good: developer save 52 with `--pose-warp=141,0`
   ran 200 s and was killed at the run limit (exit 124) with no result line. a7e56b8d9: the jump clears its flag and its
   map (`Runtime/SelfTests/PoseSelfTest.cs:456`); the same run passes now (below). No EditMode test: a coroutine on
   the live host.
4. **The close-up's fade wait counted its 20 s from -1** (dev tooling). A cover first seen 19 s or more after the
   player started was not waited for, and the run logged a false "still up after 20 s". 2aa15e4b7: `CloseUpWaits`
   (`PoseSelfTest.cs:542`, used at `:524`) and the test
   `ACoverHoldsTheCloseUpForTwentySecondsFromTheFirstFrameItIsSeen` (`Tests/EditMode/PoseCloseUpTests.cs:75`).
5. **Nothing pinned that the copies of a split vertex get one weight.** 498f3c196: `ASplitVertexSCopiesGetOneWeight`
   (`HairStackTests.cs:422`) cuts the cap down its middle column: the halves weld into one card, each pair of copies
   weighs the same, and the split cap weighs like the whole one (free end 0.318 with the field, 0.721 without).
6. **Docs were stale.** 8f0994e69, `docs/dev-tools.md:244` and `:218`: the card paragraph said every card
   casts (hair does not any more); `--shadows-hair-casts`, `--pose-warp`, the wait for a clear screen,
   `--pose-closeup-under-cover` and `HAIR no cast` were not documented.

The lane's final REPORT.md ("ready c1d856e28") was a modified file in the worktree, uncommitted; aa2cd9558 commits it as
it was.

## Checks

| | c1d856e28, before any change | a7e56b8d9, final head |
|---|---|---|
| `tools/unity.sh check` | compile ok | compile ok |
| EditMode `Hair\|PartyHair\|HairStack\|ClassicLibrary\|ShadowSettings`, census on (`FFXU_HD_CENSUS_DIR`) | 40 run, 40 passed, 0 failed, 0 skipped | 44 run, 44 passed, 0 failed, 0 skipped (`PoseCloseUp` added to the filter) |

- Results: `.scratch/unity-EditMode.ykSCGNGy.xml` (before), `.scratch/unity-EditMode.U3hw6U1a.xml` (final head).
- Player at a7e56b8d9: `FFXU build linux64: Succeeded (0 errors)`.
- x-boss hidden, developer save 105 (hiku08), defaults: `ffx selftest pose: PASS (watched 6 s, 2 reports)`. HD Yuna's
  slots 5 and 6 `HAIR no cast`; every other slot of both renderers casts. Log-scan: 0 exception/error lines. Three PASS:
  at 8f0994e69, at 8f0994e69 with `--pose-closeup-under-cover`, at a7e56b8d9.
- x-boss hidden, developer save 52, `--pose-warp=141,0`, close-up c001: at 8f0994e69 exit 124 after 200 s (finding 3);
  at a7e56b8d9 `PASS (watched 14 s, to /map/guad/guad06/: 3 reports)`. Tidus: slots 6, 7, 8 `HAIR no cast` and 0
  `HAIR casts`; slots 0-4 cast; the lens (q3100) does neither. A run fails when a hair slot still casts
  (`PoseSelfTest.cs:616`).
- x-left `tools/xleft.sh sweep 7 15 27`: at 8f0994e69 3/3 PASS, mean RGB difference 9.337 / 6.889 / 6.681; at
  a7e56b8d9 3/3 PASS, 9.224 / 6.893 / 6.681. The lane's last sweep: 9.263 / 6.893 / 6.681. Three exact map/update
  matches each time.
- Not seen live: the fade wait. The screen was clear at every close-up of my runs, so that path rests on the EditMode
  test. The lane's own logs show the wait firing under its code (cover 0.33-0.46, cleared after 0.18-0.21 s).

## Judged from code only

**The field** (`Runtime/Look/Hair/PartyHairMeshPrep.cs:776`, `:847`), run once per model load in
`AnalyzeStrands` (its only callers: `Prepare` and the hair self-test), so nothing per frame.

- Never up: `after = before + b * min(0, low - before)` (`:947`). Roots stay 0: skipped (`:945`).
- Upright cards are neither member nor voter (`:865`). A vertex whose other cards make up less than 5 % of the
  votes gets `b = 0` (`:940`) and is not written: its weight stays exactly. Pinned by
  `PartyHairFieldDampsACapOverAnotherCardAndLeavesHairAlone` (`HairStackTests.cs:356`), the census and the two new
  tests. Before this review the upright rule had no test of its own, and never-up was counted per model.
- Split vertices: mesh vertices within `WeldTol` (2e-3) are one welded vertex, and the field is written to every copy
  (`:943`), so a seam cannot open. Pinned now by `ASplitVertexSCopiesGetOneWeight`.
- Edge cases. Radius 0, negative or not a number: no field (`:856`), so B225's sway. A card with one vertex or all
  roots has no free vertex and is skipped. Degenerate triangles (area below 1e-10) are left out of the
  normals (`PartyHairMeshPrep.cs:538`); the field itself uses distance only (`wNormal` is passed to `ApplyField` and
  not read there). NaN positions take part in no pair (every comparison is
  false). `--hair-field` is read in dev builds only (`:121`); an infinite radius there is one O(n^2) pass.
- Cost. Each free vertex scans the 5x5x5 cells around it (`:857`, cell 1.25 sigma) over a spatial hash: not O(n^2).
  Prepare in the census at 0.10, without and with the field: c101 16 and 47 ms (84 cards, 8524 free vertices), c102 10
  and 29, c107 10 and 28, c001 7 and 20, c106 7 and 14; the others differ by 6 ms or less. Once per model load.
- Sway kept at 0.10 (weight, the census): c102 48 %, c101 61 %, c107 61 %, c001 63 %, c106 67 %, c103 68 %, c104 95 %,
  c002 94 %, c003-c007 and c105 100 % (one to four hanging cards each). maxRootW 0.0000 and 0 vertices above their
  weight on all 14 models, at all five radii.
- Deterministic. The dictionaries are filled in index order and never removed from, so they enumerate in insertion
  order; one thread (the Mesh API).

**Hair-only cast** (`Runtime/ClassicLibrary.cs`). A material is hair-only per renderer (`:792`), the copies are the
asset's (`HairCopy`, `:779`; one per material index, destroyed once in `Asset.Dispose`, `:827`). No shared
material is changed in place: the hair slots get their own copy (`StopHairCasting`, `:745`, `:732`).
Re-applying is idempotent (F7 and detail switches call it again). For everything that is not hair
`CastsCard(card, false)` is `card` (`Look/Shadows/ShadowSettings.cs:338`), so Off, Low, High and Classic cast as
before. `--shadows-hair-casts` is dev only (`:330`). A submesh that is not hair but draws with the hair
material keeps casting: `HairOnASharedMaterialStopsCastingAndTheBodyKeepsCasting` (`HairStackTests.cs:298`)
and `AMaterialThatAnotherSubmeshDrawsWithIsNotHairSAlone` (`:270`) pin it. The other lane tests are behavioural
except the removed one.

**Shipped play.** The PoseSelfTest changes run only under their self-test flags. Nothing refers to the stack rule any
more (class name `HairStackTests` kept, with a header saying so).

## Follow-ups

1. The census reads each GLB's primitives with the GLB's own materials (an import cache of 10 December); the player
   splits a model into two renderers and uses the game's pass states. The hair slot sets differ: standard Tidus has four
   hair submeshes in the census and three in the player, and there his hair slots have their own materials. A census on
   the player's layout would pin what ships.
2. A hair material drawn by a primitive of the same model's other renderer is not guarded: `HairOnlyMaterialsOf` is per
   renderer and `_hairMaterials` per asset (`:359`). No party model does it; it matters only if hair profiles
   grow beyond c001-c007 and c101-c107.
3. A `HairCopy` material is not returned by `Asset.MaterialsOf`, so a texture animation would not drive it. No party
   model has a texanim sidecar today.
4. `HairStrandComponent.Vertices` and `Normals` are built on every Prepare and read by tests and the self-test only.
5. A cover that outlasts the rest of the watch ends the pose run as PASS without a close-up: the watch end in `Watch`
   (`PoseSelfTest.cs:468`) does not look at the wait. Dev tooling; read from code, not seen live.

Left in `.scratch/`: `review/` (my scripts and logs; `review/pics/` has the shots and player logs of my six runs, 133 MB,
pictures unopened), `.scratch/sweep/` (the sweep's results) and `.build/player/linux64` (the reviewed player). My run
folder is removed on x-left and x-boss.
