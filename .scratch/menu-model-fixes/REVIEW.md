land with follow-ups
reviewed head a7af56f9a

# Review B511 menu-model-fixes: Auron arms, wedding Yuna feathers in the chooser

Lane ready 6e78fd199, report 4d6635589. Reviewed by glm-5.4 on 2026-12-18, 00:27 to 02:30.
Evidence: `.scratch/menu-model-fixes/review/` (logs, run scripts, the three mutation runs) and
`.scratch/xleft/<stamp>.log` (the player runs). Lock waits: the main tree's `.scratch/build-waits/`.

## Verdict

The rule is right and is now held by tests that fail on the old behaviour, and the chooser cuts what the field
cuts for all seven members of the save I ran (15 census pages over three runs, 105 of 105 figures agree).
Six things were wrong or missing and are fixed here, one commit each. Two were visible (a pop at every turn of
a member's idle loop; reserve chains stepped twice), one made the lane's own proof hollow (the census could not
fail). What is left is proof this review could not produce (follow-ups 1-6), not a known defect.

## Merge and commits

- f0adc8f4f merges ffxu-dev (415ff5e24) into the lane: clean, no file changed on both sides.
- ffxu-dev moved on during the review (dad9a9a39 at 02:20, 44 commits past the merge base).
  `git merge-tree --write-tree HEAD ffxu-dev` is clean and again no file is changed on both sides, so the
  lead's merge at land is the second one; I did not make it.
- Review commits, oldest first:
  - 5603212a4 reserve chains step once, by their figure (F1)
  - 475bca571 loop wrap is a step; one bone driver a stage (F2, F3), with the wrap test
  - 3834e832a live parts mask looks the character up (F4)
  - bbb900eee the parts census is a check (F5), with three tests
  - 8c140fdb1 drop the dead UnmappedRigChains helper (F6)
  - 62c2d3c46 whitespace: the wrap test's attribute
  - a7af56f9a two tests: a pose and the parts rule allocate nothing

## Findings and fixes

F1. A reserve portrait's chains had two movers (5603212a4). `StateView3D.TickReplacementCloth` stepped the
holder and the figure's `AfterPose` stepped the same chains again, so they moved twice a frame, and only while
another actor in the battle had chains, which is when the world's step ran. The world now passes a holder over
when its figure has chains. Not seen live and not tested: no battle with chains on a reserve member was run.

F2. The turn of an idle loop was taken for a cut (475bca571). The chooser poses a member on its idle's clock
taken modulo the loop's length, so the clock goes back once per loop; `AfterPose` read that as a jump and
re-seeded the chains at their authored rest. A spray that had settled under its own weight snapped back and
swung out again, once per loop. `AfterPose` now takes the loop's length and a pose across the seam is one step.
Test `ClothSideTests.AWrappedIdleClockStepsTheSpraysAcrossTheSeam`: a step across the seam differs from an
ordinary step by less than 0.05 degrees, a cut by more than 0.5 (3.40 in the fixture).

F3. A second bone driver per member (475bca571). The stage indexed a member's bones with its own
`StateView3D.BoneDriver`, then `MenuFigure.Build` made another. Build takes the stage's.

F4. The live mask could come from a stand-in (3834e832a). `LiveHiddenMask` took the first staged actor of a
game model in dictionary order; with two actors of one model in the room a hidden stand-in could answer for
the character the player sees. One lookup now prefers the actor that is drawn, and a culled one is still its
character's. With hidden parts switched off it says "none" only for a character that is in the room. This is
hardening by reading: I found no save with two actors of one model, so it was not reproduced.

F5. The census could not fail (bbb900eee). `--picker-models` logged chooser against field and the run passed
whatever it said. The self-test now fails its run when a figure cuts other parts than its rule
(`MenuFigure.PartsAgree`, `PartyPickerStage.PartsCensus`, `CutModelsOf`), and three EditMode tests hold the
comparison: every party model under six field masks and under the game's rule outside the room, an outfit never
cut partly, and the census naming a figure that differs.

F6. `RetargetClipPose.UnmappedRigChains` had no caller left (8c140fdb1, 44 lines).

## The parts rule, case by case (item 1)

`MenuFigure.PartsMask(live, gameModel, visualModel, clawOn)` is the one rule: the hidden-parts mask of the
character when it is in the room, else the game's menu rule (`HiddenParts.MenuDefault`: Auron's c003 hides
model 1, the game's `tk.rs` key 3; key 7 shows it; nobody else is cut), plus Rikku's claw; then the field's own
remap to the visual model (`ModelDetailSettings.RemapHiddenPartsMask`).

| Case | What happens | How I checked |
| --- | --- | --- |
| Member not in the room | the game's menu rule: c003 cuts model 1, the rest nothing | `PartsMaskFollowsTheFieldThenTheGame`; the census test with Auron outside the room (1 figure, 1 agree, 1 on the menu rule) |
| Character in the room, parts hidden by the game | the character's own mask, read again at every pose | `EveryPartyModelCutsWhatItsFieldCharacterHasHidden` (c001-c008, six masks each); live: c003 hidden 1, applied 1 in all three runs |
| Character hidden or culled | still its character's mask: the lookup prefers the actor whose root is active, else the first staged | by reading only (follow-up 5) |
| Costume swap or F7 with the menu open | parts are computed at every pose and never cached, so the next pose shows the change; an outfit is all or nothing | `AnOutfitFigureIsNeverCutPartly`; Classic pinned on the command line: 7 of 7 on 5 pages. No F7 press during an open was run (follow-up 8) |
| Pooled instance shown for another character | shown whole again, then cut by the new character's rule | `APooledInstanceIsShownWholeAgainForAnotherCharacter`, `APartyMemberStagedWholeGetsTheSameCutsAndReturnsWhole` |
| Classic look | the same rule on the Classic models | live run with `--look=classic`: 7 of 7 on 5 pages, the same masks as Remastered |
| Every party model | c001-c008 in the test; c001-c007 live (c008 is not in the party of developer save 82) | the test and the census |
| Stale live mask | cannot outlive a pose: a figure keeps no mask; the census names a figure whose cuts differ from its rule | `TheCensusNamesAFigureThatCutsAnotherPartThanItsRule` |

## The figure's cloth (item 2)

- Reset: the first pose and any jump of the pose clock (0.25 s or more, `MaxStepSeconds`) is a cut, which seeds
  the chains at their rest; a pause holds them. The fixture shows it: a cut puts the spray back at its rest,
  3.40 degrees from where it had settled.
- No state shared with the field actor: a figure owns its `ClothChains`, built on the figure's bones by the
  field's builder (moved into shared code, not copied) and stepped on the figure's own pose clock; nothing
  reads the field actor's chains. In battle a reserve holder's chains now have one mover, the figure (F1).
- No NaN on the first frame: the first pose is a cut and steps nothing, so no chain is stepped from an unseeded
  state. The wedding run's angles are finite (Cloth.0: field 90 degrees, authored 91).
- Where the field has no chains for a model (c004, c006, c007 here) the chooser hangs chains on it (2, 4, 4),
  as it did before this lane; the agree count is about cuts.

## One path (item 3)

- The chooser (`PartyPickerStage` -> `MenuFigure.Build`), the reserve portraits
  (`StateView3D.EnsureReserveHolderCache` -> `MenuFigure.OnRig`) and the loading pool (`LoadingView.StageParts`)
  all build a `MenuFigure` and all take their cuts from `PartsMask`. `ReserveHiddenMask` and
  `ApplyRikkuArmHide`, the old paths, have no reference left.
- The formation screen is not a figure path: `Runtime/UI/Formation/` (4 files) references none of MenuFigure,
  PartyPickerStage, PartyPickerView or StateView3D. The report's "chooser, formation and the battle's reserve
  portraits" overstates it; the code is right.
- `StateView3D`'s changes touch the reserve holders, the bone driver and the menu's mask lookup only; the
  pass-over in `TickReplacementCloth` is gated on `_reserveHolderNodes`, so field drawing is as before. The
  brief's filter (Formation, Portrait, ReserveIdle, LoadingView are in it) passes.

## Cost and allocations (item 4)

Main-thread work of the chooser's first open (all 7 members posed and drawn), from the self-test's own line:

| Run | worst frame | mean | frames | picker's own work, at most | GC in all |
| --- | --- | --- | --- | --- | --- |
| Remastered | 60.31 ms | 21.42 ms | 15 | 5.24 ms | 86736 B |
| wedding Yuna | 84.68 ms | 32.83 ms | 15 | 5.87 ms | 87728 B |
| Classic | 28.91 ms | 9.88 ms | 17 | 3.84 ms | 66432 B |
| the lane's two runs at ready | 60.71 / 60.49 ms | 24.25 / 25.60 ms | 16 | 31.25 / 4.25 ms | 89824 / 83600 B |

- Staging is 0.00 ms in the open (the 7 models are staged before it); draw recording 3.32 / 3.09 / 2.72 ms;
  12 stage draws, no fallback.
- The Remastered open is not slower than at ready (60.31 against 60.71 and 60.49 ms worst) and the picker's own
  part of it is 4-6 ms. The worst frame is not the picker's: 55 ms of the 60 (79 of the wedding's 85, 25 of
  Classic's 29) is someone else's work, which I did not trace (follow-up 6).
- Not measured: render thread and GPU time of the open (the hidden run logs main-thread work only), and
  `MenuFigure.Build`'s own cost (follow-up 3).
- Allocations: a pose of a figure with chains and the parts rule allocate nothing, held by two tests
  (a7af56f9a); both fail when one allocation is added to each.

## Tests are real guards (item 5)

Each mutation was one run with the fix or rule undone; the file was restored after (0 sites left).

| Mutation | Result |
| --- | --- |
| the loop wrap is a cut again (the wrap line removed from `AfterPose`) | `AWrappedIdleClockStepsTheSpraysAcrossTheSeam` fails: "a step across the seam is the same step as any other (differs by 3.400)" |
| menu Auron keeps his second arm (`MenuDefault` gives c003 nothing) and a menu figure gets no chains | 8 of 34 fail. The lane's five: `AnAuronFigureCutsTheArmTheGameHides`, `APooledInstanceIsShownWholeAgainForAnotherCharacter`, `APartyMemberStagedWholeGetsTheSameCutsAndReturnsWhole`, `PartsMaskFollowsTheFieldThenTheGame`, `AMenuFigureKeepsTheWeddingFeathersAsTheFieldDoes`. Three of this review with them: `EveryPartyModelCutsWhatItsFieldCharacterHasHidden`, `TheCensusNamesAFigureThatCutsAnotherPartThanItsRule`, the wrap test. `AnOutfitFigureIsNeverCutPartly` passes, as it should |
| one allocation added to `AfterPose` and one to `PartsMask` | the two allocation tests fail (2 of 2): "allocations on this thread, each time it runs" |

## The census (chooser against field)

- In the player: `--picker-models` now fails the picker self-test when a figure cuts other parts than its rule.
  Run on x-boss (hidden, one at a time), developer save 82, `--party=00010203040506ff --picker-models --mute`;
  PASS in all three, and "census 7 figures, 7 agree, 0 on the menu rule" on each of the 5 pages:

| Run | Log | Look |
| --- | --- | --- |
| field outfits | 20261218-014308-3206289 | Remastered (F7 switches) |
| wedding Yuna (`--yuna-outfit=wedding`) | 20261218-014420-3274101 | Remastered |
| Classic (`--look=classic`) | 20261218-015815-3989883 | Classic (pinned) |

- The world side of the census: slots 0-6 are c001, c002, c005, c007, c006, c003, c004; c003 hidden 1,
  applied 1 (its model 1 submeshes cut); the others none; the two NPCs in the room (n069, n226) hidden none.
- In EditMode: c001-c008 under six field masks each, and under the game's rule with the member out of the room.

## Checks (numbers)

- `tools/unity.sh check`: FFXU compile ok (01:02:30, on the runtime code as committed; the later commits are
  tests and whitespace, compiled by the test runs).
- `python3 -I tools/check-test-filter.py`: ok.
- The brief's filter on the reviewed head a7af56f9a: 367 tests, 360 passed, 0 failed, 7 skipped (02:19:29,
  21.2 s). The same filter after the merge and fixes, before the last two tests: 365, 358, 0, 7.
- `MenuFigureTests` and `ClothSideTests` with the two allocation tests: 36 of 36.
- Player build from the review's runtime code: built 01:43:07 (the same runtime as the reviewed head).
- x-boss cleaned after each chain (01:45:45, 01:59:17).
- Not run by this review: the sweep (its hold-exact checks cannot see drawing hunks), a battle (F1's path),
  the full EditMode suite.

## Lock waits

Logged step by step in the main tree's `.scratch/build-waits/menu-model-fixes.md`. The long ones: the compile
check 14 min 42 s queued; the brief's filter 11 min 4 s of wall for 16.5 s of tests; the build 11 min 22 s;
the allocation tests' mutation run about 4 min queued. Two short runs were my own test's growing pains, a
compile error (44 s) and its failing first version (1 min 34 s). One queue wait ended in a tooling error, not
a run: `tools/shared.sh` line 135 read a slot holder's `/proc/<pid>/cmdline` as that process exited
(02:06:22) and the command exited 1 (follow-up 7); the re-run passed.

## Implementer quality

Well:
- The rule is one small pure function with the game's source named (`tk.rs` keys 3 and 7), and the field's own
  remap is used rather than a copy of it.
- The field's chain builder was moved into shared code, not copied, so the chooser gets the chains the field
  gets; the old reserve paths were removed, not left beside the new one.
- Tests were written with the code and are real guards: all five of the lane's fail when the menu rule or the
  figure's chains are undone.
- The report has numbers (frame work, cloth angles, the census lines) and says what was not run.
- `--picker-models` is the right instrument for "chooser equals field"; ffxu-dev was merged and the cloth
  tests re-run as the brief asked.

Badly:
- A reserve portrait's chains had two movers; no test and no battle run covered the reserve path.
- The census was a log line: the self-test passed whatever it said, so the lane's main proof could not fail.
- The turn of an idle loop was taken for a cut: a pop once per loop on every member with chains. The census
  compares cuts and settled angles, not motion, so it could not see it.
- "Check and the filter last ran 12 commits earlier" than the head the report names.
- The report calls the formation screen a figure path; it is a 2D list and draws no figure.
- Smaller: a second bone driver per member; the live mask taken from the first actor in dictionary order; a
  dead helper left in `RetargetClipPose`; a doc line at column 0 inside a list.

## Follow-ups

1. F1 is unproven live: run a battle with a reserve member that has chains (wedding Yuna, or a member with
   ornaments) and another actor with chains on the field; the portraits' chains should move once a frame.
   Add a test when a reserve fixture exists.
2. Measure the pop at the loop seam on real models (the fixture gives 3.40 degrees on the wedding spray): a
   before-and-after number in a census line, not only a test.
3. Time `MenuFigure.Build` per member under `--picker-models`.
4. Developer saves for the census's other branches: a live mask that differs from the menu rule with the member
   in the room (save 82's Auron is hidden 1, which is the menu rule), and a member out of the room.
5. The hidden or culled character case is by reading only.
6. The chooser's worst open frame (60-85 ms) is not the picker's own work (at most 5.9 ms): find whose it is,
   and measure render thread and GPU for the open.
7. `tools/shared.sh` line 135: the slot wait dies when a holder exits while its cmdline is read (for the
   build-tools owner).
8. An F7 press while the chooser is open was not run.

## Owner check

In the next build, with Auron in the party: open the party chooser (triangle) in Remastered and in Classic
(F7). Auron should show one sleeve and one bare arm in the chooser, the same as in the room, on every page.
With the wedding dress on Yuna (`--yuna-outfit=wedding` on the command line, or a save that has it), open the
chooser and let her stand through a whole turn of her idle: the feathers hang and swing as they do in the
field and do not jump or swing out once per turn; her legs and boots show. Swap members, change pages, close
and open again. In a battle, put a member with long hair or cloth in the reserve row: the portrait's hair and
cloth should move as smoothly as the ones on the field, not twice as fast.
