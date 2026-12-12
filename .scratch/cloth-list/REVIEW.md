land with follow-ups
reviewed head 8134cb6281f3f1ded8d89e0eeb69178ae6b45a6b

# Review B242 cloth-list (high effort)

The lane's work holds: a kept list reads everything the old build read, and every rule I broke failed a test. I found
eight things to fix, all fixed in four commits. The lane's aim (Third person within 1 ms of Game) is still not met:
that is a follow-up, not a defect of this lane. Code head `8c4805921`; the report `454fe9af7`; this file comes on top.

## Findings and fixes

1. **kino07's 449 of 449 rebuilds: a bug, not a key that changes.** An HD hair group's entry (`Source.Group`) was built
   without `e.Group`, so the kept update looked for the placeholder surface `Surface(0, 0, 0, TotalSlots, 2)`, found no
   segment and refused every update. Fix `11d0e9632`. Measured: kino07 builds again in 0 of 449 list frames (was every
   one); the hall is as before (18 and 9 builds of 974 and 786). kino07 is no cheaper for it: a list frame is
   0.54-0.58 ms, 0.40-0.43 of it the hair groups' texels, which every update writes again (follow-up 2).
2. **A kept update left the unmatched count and its warnings stale** (`Shown.Unmatched`): a game segment no surface
   took, arriving mid-scene, was not counted until the next build. `11d0e9632`: the scan runs on a kept update.
3. **A forced surface's reference was wrong on a kept update**: `Measure` always took the last fallback slot, so with
   two or more forced surfaces all but the last were measured against another slot. `11d0e9632`: it takes the slot.
4. **Two smaller gaps in the rule**: an Off hair group whose actor lacks the bone was rebuilt every update
   (`GroupHasBone` makes the check exact), and the segment of a forced swapped surface was not marked taken.
   `11d0e9632`.
5. **The stamps lost time**: a refused attempt's read was dropped (the lane's kino07 cost logs print native read
   0.000), and on a kept update a swapped actor's surfaces stood in no part (`swapped 0.000` beside 0.46 ms).
   `11d0e9632` and `8c4805921`.
6. **No reason counter**: `ClothView.ListRebuildWhy` / `RebuildsSince`, printed by the self-tests as "built again in N
   (reasons)". `11d0e9632`.
7. **Tests**: no camera-switch test, and the rule "the game's cloth came back for a C# cloth surface" failed no test
   when broken (a mutation left 23 of 23 green). `bfd81b13a`: five tests, 24 in all (a camera switch on a held frame,
   a hair group kept and writing what a build writes, the unmatched count on a kept update, a forced surface measured
   against this update's segment, the game taking a C# cloth surface over). They needed one seam in the view:
   `GameStateView.OwnCameraForTest`.
8. **Report**: 1,284 words to about 400 and the tables, with the review's rows and kino07's result. `454fe9af7`.

## 1. The rebuild rule (read; then broken rule by rule)

| What the old build read | Where it is now |
|---|---|
| the actor set and slots | `actors.Count` against the keys' count; `ActorKey.Slot` |
| model, visual model, model instance | `ActorKey`: model, visual, instance |
| a swap (`IsModelSwapped`), replacement rigs, an override owning the root | `ActorKey`: swapped, replaced, away |
| `Shown`, `Drawn` under own cameras, forced | `ActorKey`: shown, drawn, forced |
| `GameStateView.OwnCamera` switching | `TickList` builds when it differs from the build's camera |
| F7 (look switch), model detail, an actor revision | `ClothView.NeedsRebuild`; a held game builds too |
| `ClothFallback.Enabled` | the flag the list was built with |
| a cut, the room or level | `view.Cut`, `_level` |
| a late or missing frame | `_retry` |
| the previous frame for interpolation | read again on a kept update |
| the texels | written again on a kept update |
| a segment gone or of another size | `SegmentOf` and the point count per entry |
| a segment found for a skinned or a C# cloth surface | refuses |
| a hair group's segments and the actor's bone | `SegmentOf` with the group; `GroupHasBone` |
| the game's unmatched segments | scanned on a kept update and on a build |
| a forced surface's game reference | measured against this update's segment |

Rules broken on the review's build (`rmut.py`), each failing this test:

- keys: `AnotherModelInstanceBuildsAgain`, `TheForcedListChangedBuildsAgain`, `TheGameNotDrawingACharacterBuildsAgain`.
- camera: `ACameraSwitchBuildsTheListAgainWithoutANewUpdate`.
- cut: `ACutBuildsAgain`.
- taken (the game's cloth back for a C# cloth surface): `TheGameSimulatingACClothSurfacesClothBuildsAgain`.
- skinned: `TheGameTakingASkinnedSurfaceOverBuildsAgain`.
- group: `AHairGroupKeepsItsPlaceOverAPlainUpdateAndWritesWhatABuildWrites`.
- unmatched: `AKeptUpdateCountsTheGamesUnmatchedSegmentsAgain`.
- measure: `AKeptUpdateMeasuresAForcedSurfaceAgainstThisUpdatesSegment`.

The lane's (`logs/mut.log`, read): the actor count 2 tests (`AnActorComingBuildsAgain`, `AnActorGoingBuildsAgain`);
room `AnotherRoomBuildsAgain`; late `ALateFrameBuildsAgainAndSoDoesTheNextUpdate`; a segment gone or of another size
2 tests; the texel refill 3 tests. Its `taken` is the skinned rule. A transferred segment of another size changes
nothing, as meant.

- **A camera switch with no new game update, F7**: both roads are covered. The runtime's `NeedsRebuild` fires on the
  own-camera and look changes; `TickList`'s own check and the `rebuild` flag come before the "no new update" return.
- **`TryFallback` and `ClothFallback.Stop`**: a kept C# cloth entry re-checks what the build checks (renderer, the state
  and its source mesh, `Broken`, its place in `_fallback`); the game drawing the surface again, or no longer drawing
  the character, refuses. A kept list cannot keep a fallback the build would stop, nor stop one it would keep.
- **Counters**: `Updates`, `Late`, `MovingUpdates`, `Shown`, `ListRebuilds`, `ListRefreshes` and `BlockWrites` are set
  on a kept update as on a built one. `Shown.Unmatched` was not (finding 2).

## 2. `--cloth-list=rebuild`

`ClothView.RebuildEveryUpdate = GameSettings.Arg("cloth-list") == "rebuild"`: a command-line flag, not a saved
setting. With it the condition is the old rule's (`fresh || rebuild || _retry`) on the lane's cheaper build. The lane's
log: built again in 967 of 967 (Game) and 784 of 784 (Third); the list 0.189 and 0.242 ms.

## 3. IL2CPP and allocations

Read: `ActorKey` is a `readonly struct` with `IEquatable<ActorKey>`, `Entry` a struct, both in reused lists; the 21
lambdas are expression-bodied members, not closures; no boxing, reflection or new `MemoryMarshal` use; `_scanned`,
`_matched` and `_indices` are reused. Measured: cloth tick GC 0 B a frame (kino07 cost, on and off). An IL2CPP build
was not run: the checks and the players are Mono.

## Checks (final build 8c4805921)

- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "Cloth|Camera|BoxHold|HdSleeves"`: 232 run, 230 passed, 0 failed, 2 skipped.
- Mutations: above (`logs/review-mut.log`, `review-mut2.log`, `review-chain3b.log`, `rmut-*.log`).
- Players on x-left through the lane's scripts, on bfd81b13a (the commit before 8c4805921, which changes stamps only):
  - kino07 look (`kino.sh review-look look`): PASS. x1 accuracy 0.68 / 0.59 / 2.06 (bind pose 3.55), peak stretch 1.70,
    peak speed 169, fastest pin 164, Third orbit 1.48 (wild slot 47), 6 re-entries: within the lane's five runs.
  - hall (`hall.sh review-third Game,Third`; others' GPU 0.80 % mean, 1.10 % max), mean / p95 / p99 ms: Game 2967
    scene frames work 5.20 / 8.48 / 9.41, render 1.11 / 1.41 / 1.60, GPU 4.66 / 5.31 / 5.63; Third person 1654
    frames work 6.40 / 9.11 / 10.75, render 1.22 / 1.57 / 1.93, GPU 4.69 / 5.11 / 5.31. Third minus Game **+1.20 ms
    OVER** (limit 1.00; p95 +0.62, within); like for like work +1.15, render +0.11, GPU −0.00.
  - Stamps like for like: the list Game 0.183 / 0.448 ms (built again 18, kept 956), Third 0.214 / 0.672 (9, 777);
    cloth tick Game 0.21, Third 0.78 (pose 0.18, job 0.28, upload 0.04). The lane's own run agrees.
  - `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact map/update matches, 3/3 within 12/255 (mean RGB difference
    6.68-9.34).
  - kino07 cost (`kino.sh review-cost cost 15` on bfd81b13a, `review-cost2` on 8c4805921; exclusive, last): built
    again in 0 of 449; a list frame 0.54-0.58 ms: native read 0.09, swapped 0.40-0.43, match 0.02; cloth tick 0.37 ms
    on, 0.09 off; GC 0 B a frame.
- The report's numbers against `logs/` (`report.py`, `marks.py`): the hall, look and stamps tables agree. Third's cloth
  tick before prints 0.93 here (the lane wrote 0.94); the trimmed report has 0.93. `marks.py` crashed on logs without
  the list stamp; guarded.
- Boxes: x-left's lane folder removed twice (591 MB with the hall's save pack, then 262 MB after the last run), x-boss
  had nothing; `ls` finds no lane folder on either.

## Follow-ups

1. Third person within 1 ms of Game: the C# cloth step, 0.58 ms a frame under Third (B241's follow-up 3: pack
   0.13-0.17, copy back 0.05-0.07; the pose in the job 0.18). The list costs the same under both cameras.
2. kino07: 0.40-0.43 ms of HD hair group texels a list frame (five characters); the list's own part is 0.11 ms.
3. First person was not run again on the review's build (the lane's runs: +0.77 before, +0.59 after, both within).
