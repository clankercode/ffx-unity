land with follow-ups
reviewed head 027e3cf15

# Review B511 menu-model-fixes: Auron arms, wedding Yuna feathers in the chooser

Lane ready 6e78fd199, report 4d6635589. Reviewed by glm-5.4 on 2026-12-18, 00:27 to 02:30.
The lead then held the land: in the lane's wedding stills Yuna was giant and cropped, and the owner's report of
12-18 02:35 (build 236) asks for the whole party on one scale. The hold was worked 02:47 to 04:15 on the tree
merged with ffxu-dev; the new head is 027e3cf15.
Evidence: `.scratch/menu-model-fixes/review/` (logs, run scripts, the four mutation runs),
`.scratch/menu-model-fixes/shots2/` and `shots3/` (the hold's stills) and `.scratch/xleft/<stamp>.log` (the
player runs). Lock waits: the main tree's `.scratch/build-waits/`.

## Verdict

The rule is right and is now held by tests that fail on the old behaviour, and the chooser cuts what the field
cuts for all seven members of the save I ran: 15 census pages over three runs in the first pass and 35 over seven
runs in the hold, 350 of 350 figures agree. Six things were wrong or missing in the first pass, one commit each.
Two of them were visible (a pop at every turn of a member's idle loop; reserve chains stepped twice), one made the
lane's own proof hollow (the census could not fail), and the lane's before-and-after pictures showed a check's
close-up, not the chooser.

The hold is answered in its own section. The giant, cropped wedding Yuna is lane B247's garment close-up
(`--picker-closeup`), which the lane's `shots.sh` switches on; the picker itself draws her whole and at the party's
size, with B507, B514 and B515 in the tree. The owner's rule (one scale and one camera distance for the whole
party) is in since 2d1daf7fc, held by three tests and by a frame census that fails `--picker-models`; seven runs
pass it on five pages each. What is left is a choice for the owner (follow-up 11), not a known defect.

## Merge and commits

- f0adc8f4f merges ffxu-dev (415ff5e24) into the lane: clean, no file changed on both sides.
- e401c3ace merges ffxu-dev again for the hold (eacfc97e8, with the lands of B507 x2-yuna, B514 walk-model-yuna
  and B515 in it): clean.
- ffxu-dev moved on again (5154593a7 at the time of writing, 84 commits past eacfc97e8; 72b7f6018, the brief's text
  of the owner's rule, is among them and not in my merges). `git merge-tree --write-tree HEAD ffxu-dev` is clean;
  one file is changed on both sides, `docs/dev-tools.md`, in different hunks. The lead's merge at land is the third
  one; I did not make it.
- Review commits, oldest first:
  - 5603212a4 reserve chains step once, by their figure (F1)
  - 475bca571 loop wrap is a step; one bone driver a stage (F2, F3), with the wrap test
  - 3834e832a live parts mask looks the character up (F4)
  - bbb900eee the parts census is a check (F5), with three tests
  - 8c140fdb1 drop the dead UnmappedRigChains helper (F6)
  - 62c2d3c46 whitespace: the wrap test's attribute
  - a7af56f9a two tests: a pose and the parts rule allocate nothing
  - 2d1daf7fc one party frame; frame census; yaw knob (F8), with three tests; the docs say what the close-up is (F7)
  - 027e3cf15 the frame census sorts through FloatSort (lane B315's rule test caught a `List.Sort` of mine)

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

F7. The lane's wedding stills show a check's close-up, not the chooser (no code change; `docs/dev-tools.md` and
`docs/cloth.md` say what the knob does now). The numbers are in "The hold".

F8. Every member was fitted to its own cell (2d1daf7fc). Lane B480's rule measured each member and gave it a
camera distance of its own, so a short member was drawn as tall as a tall one. The owner (12-18 02:35, build 236,
Sphere Grid, Choose a member): "Yuna is about the right size here. We should actually probably show all the party
on the same scale, like wakka's head is like 2x yuna's and aurons." The party has one frame now
(`PartyPickerStage.PlaceParty`): its half-height is the most any member needs alone, every member gets that one
and stands with its feet on one line, and no member is scaled. Details and numbers are in "The hold".

## The hold

### 1. Why the lane's wedding Yuna was giant and cropped

- The lane's `shots.sh` takes its wedding stills with `--yuna-outfit=wedding --picker-closeup=c121`. The close-up
  is lane B247's garment check. For the member it names, `PartyPickerStage.CameraOf` puts the camera at 0.42 of
  its distance, so the figure is 2.38x, and at the hips (the centre half a frame lower): her head and shoulders
  are off the cell by design. The lead read about 2.5x in `shots/before-wedding/01` and `after-wedding/01` and
  `07`, which is that.
- It is not the flag's path. `--yuna-outfit` (and `--x2-yuna`) only ends in
  `ModelDetailSettings.YunaOutfitPreference`, the preference the Settings page writes too, and the model is
  resolved from it by the same code for the chooser as for the field. Every member goes through the same `Frame`,
  wherever its model came from.
- It is not a regression of B507, B514 or B515. Their land commits (343408ada, 2567e6dbf, ffb08681a) touch no
  file of the chooser's folder, `MenuFigure`, `ModelDetailSettings` or `HiddenParts` (B515 changes
  `UserSettings.cs` for its own setting). Since my first merge one commit touches one of those files, B509
  shop-lists. All three lanes are in the tree of the seven runs below, and there the product path draws her whole:
  her box is 0.08-0.67 of the cell with the cursor on another row.
- I had accepted the lane's stills without looking at the figures' framing. They are judged in part 3.

### 2. The owner's rule: one scale and one camera distance

- Rule, as the brief has it: one world scale and one camera distance for every member, from the standard models;
  no per-model fit; outfit, HD and X-2 swaps keep their character's scale.
- `Frame` measures a member as before and keeps what B480's rule would have given it alone (`Member.OwnHalf`).
  `PlaceParty` then takes the largest of those over the framed members and gives it to all of them:
  `HalfHeight`, feet on the floor of the cell (`Centre.y = FitLo + half x (1 - 2 x PickerFraming.Feet)`,
  `FloorV = PickerFraming.Feet`). A member is never scaled. A member named by `--picker-closeup` keeps its own
  frame: that is a check's framing. It runs after every `Frame` and in `Open` when the number of cells changes.
- The under-cursor dolly (1.04 to 0.92) and the last-resort pull-back for gear are as B480 left them; the pull-back
  did not fire in these runs (`stage draws 12 (fallback 0)`).
- The frame census (`--picker-models`, now a check that fails the run): per figure its height against the median
  of the staged figures (bound `MaxFitOverMedian`, 1.3), whether its box from feet to head lies in its cell with the
  cursor elsewhere and on it, and whether it is on the party's one half-height.
- Measured on the Status page of the three wedding runs (log 20261218-035454-1521212 among them), cursor on row 0.
  Fit height is feet to head in the stage's units; the share of the cell is where feet and head land.

| Member | Fit height | Of the median | Feet to head in the cell | Under the cursor | Size against the old rule |
| --- | --- | --- | --- | --- | --- |
| Kimahri c004 | 16.85 | x1.16 | 0.08-0.75 | 0.01-0.77 | 1.00 |
| Auron c003 | 16.01 | x1.10 | 0.08-0.72 | 0.01-0.73 | 0.95 |
| wedding Yuna c121 | 14.86 | x1.02 | 0.08-0.67 | 0.01-0.68 | 0.88 |
| Lulu c006 | 14.54 | x1.00 | 0.08-0.66 | 0.01-0.67 | 0.86 |
| Yuna c002 (field outfit, other runs) | 14.14 | x1.00 of 14.14 | 0.08-0.64 | 0.01-0.65 | 0.84 |
| Tidus c001 | 12.98 | x0.89 | 0.07-0.60 | 0.01-0.60 | 0.77 |
| Wakka c005 | 11.68 | x0.80 | 0.07-0.54 | 0.00-0.54 | 0.69 |
| Rikku c007 | 10.65 | x0.73 | 0.07-0.50 | 0.00-0.49 | 0.63 |

- How to read the last column: Kimahri is the tallest, so the party's frame is his own and his size did not
  change. Under the old rule every member filled its cell as he does (no member's frame was widened by its width:
  the widest fit box, Wakka's, is about 6 against the 8.3 that would do it), so the others are now drawn at
  fit / 16.85 of their old size. Before, Wakka (11.68) stood as tall as Kimahri (16.85): 1.44x his proportion.
  The tallest is 1.16x the median and 1.58x the shortest.
- The fit heights move with the idle pose from page to page (Tidus 12.98-13.55, Kimahri 16.41-16.85).

### 3. New stills (untracked, in this lane's worktree; developer save 82)

All 1920x1080. Each folder holds 16 pictures, `{01-status-select, 02-status-select, 03-status-strip,
04-status-strip, 05-abilities-select, 06-abilities-select, 07-use-on-whom, 08-use-on-whom}-{a,b}.png`: the odd
numbers Remastered, the even ones Classic, `a` and `b` two moments of the idle.

- `.scratch/menu-model-fixes/shots3/wedding-front-1080/`: wedding Yuna, the chooser's own view (her front; the
  chooser does not turn its figures).
- `.scratch/menu-model-fixes/shots3/wedding-back-1080/`: the same from behind, taken with `--picker-yaw=180`, a
  knob this review added for the checks.
- `.scratch/menu-model-fixes/shots3/close-front/` and `close-back/`: with the garment close-up
  (`--picker-closeup=c121`), the framing the lane's stills were taken in. The close-up names the model as the
  Remastered look shows it, so in Classic these runs show whole figures.
- `.scratch/menu-model-fixes/shots2/party-front/`: the field outfits, 1280x720.
- Two sheets for a quick look: `.scratch/menu-model-fixes/review/owner/sheet-1080.png` (front and back, both
  looks) and `sheet-back.png` (the back, zoomed).

What they show, with the numbers of part 2:

- Wedding Yuna is whole in both looks, from the front and from behind, and the height of the party: 0.08-0.67 of
  her cell against Kimahri's 0.08-0.75 and Tidus's 0.07-0.60.
- Front: the feather fringes hang down both sides of the skirt's front slit, as in the owner's picture of build
  229 ("whole and the same size as the others"); no feather sticks out sideways and there is no dark gap between
  them, the two things wrong in that picture.
- Back: the back feathers are the small white ones at her waist, beside the bouquet, flat against her back in
  both looks; nothing sticks out and nothing shows below the hem.
- Classic, from behind, on the Status page: a small dark grey fragment (about 12x20 px) shows through the back of
  the skirt near the hem (`shots3/wedding-back-1080/02-status-select-classic-{a,b}.png`). Not in Remastered and
  not on the use-on-whom page. I did not identify it (follow-up 10).
- The party row: Wakka's and Rikku's heads are now in proportion to Yuna's and Auron's, which is the owner's
  complaint. The Status strip and the other pages are on the same frame and look right.

### 4. Tests of the hold (EditMode, `PartyPickerTests`: 62 of 62)

- `EveryFigureIsSizedByTheSameRuleAndNoneIsClippedByItsCell`: four figures 2.0, 2.0 with a train, 1.4 and 2.5
  tall in one party. The census gives 4, 4, 4, 4; all four are on the tallest's half-height (0.5 x 2.5 x 1.42
  within 3e-3) with their feet on one line, each inside its cell with the cursor elsewhere, each drawn in
  proportion (1.4 / 2.5 of the tallest within 1e-2, the cell camera's small pitch), and the train changes nothing.
- `TheFrameCensusNamesAFigureTooTallForTheOthersAndOneClippedByItsCell`: a 4.0 figure among three 2.0s is x2.0 of
  the median (the bound is 1.3) and is named; a member put on another half-height and one pushed out of its cell
  are named with the reason; a close-up figure is left out.
- `ACellCameraTurnedByTheChecksYawSeesTheFigureFromBehind`.
- They failed first on my own first version (03:10:22): the party's half-height started at NaN, so no member's
  need was ever taken.

### 5. Live runs on the merged tree

x-boss, hidden, developer save 82, one at a time: `--selftest-party-picker --devsave=82
--party=00010203040506ff --picker-models --mute`, plus the first column. The player was built at 03:41:22 from the
tree that became 2d1daf7fc. 027e3cf15 changes one line of the census (the sort) and the player was not run again;
the EditMode tests of that head cover it.

| Run | Log | First open: worst (mean), frames | Picker's own | Parts | Frame |
| --- | --- | --- | --- | --- |
| wedding Yuna, front, 720p | 20261218-034123-881803 | 37.52 ms (13.26 ms), 17 | 5.08 ms | 7 of 7 | 7 of 7 |
| from behind, 720p | 20261218-034501-1059671 | 40.12 ms (13.19 ms), 17 | 5.46 ms | 7 of 7 | 7 of 7 |
| field outfits, 720p | 20261218-034640-1153956 | 39.54 ms (11.06 ms), 17 | 4.76 ms | 7 of 7 | 7 of 7 |
| close-up, front, 1080p | 20261218-035223-1409035 | 41.54 ms (13.93 ms), 17 | 5.07 ms | 7 of 7 | 7 of 7, then 6 of 6 |
| close-up, behind, 1080p | 20261218-035339-1466400 | 42.17 ms (13.03 ms), 17 | 5.24 ms | 7 of 7 | 7 of 7, then 6 of 6 |
| wedding Yuna, front, 1080p | 20261218-035454-1521212 | 39.66 ms (13.36 ms), 16 | 5.72 ms | 7 of 7 | 7 of 7 |
| from behind, 1080p | 20261218-035609-1579963 | 40.51 ms (14.65 ms), 16 | 5.54 ms | 7 of 7 | 7 of 7 |

- Parts: figures that cut what their field character cuts, over the five pages. Frame: figures within 1.3x of
  the median, whole in their cells and on the party's one half-height, over the five pages.
- All seven PASS, each with "census 7 figures, 7 agree, 0 on the menu rule" on its five pages and "frame 7 figures,
  7 on the party's one camera distance, 7 within x1.3 of the median height, 7 whole in their cells". In the two
  close-up runs the frame census leaves the close-up figure out on four pages ("6 figures, 6, 6, 6").
- Costs, as the first pass measured them (main-thread work, sleeps and waits left out): the first open's worst
  frame is 37.5-42.2 ms here against 60.3-84.7 ms in the first pass and I do not claim the drop: the picker's own
  part is the same (4.8-5.7 ms against 5.2-5.9), the worst frame is other code's (follow-up 6), and the tree has
  other lanes' work in it since. Render thread and GPU were not measured, as before.
- The fit line of the wedding model, on every page: fit 14.86, all bones 25.15, the lowest bone 9.96 below her
  soles (the others': 0.3-0.7). Nothing shows below the hem in the stills; see follow-up 10.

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

## Cost and allocations (item 4, first pass)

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
- The hold's seven runs are in "The hold", part 5.

## Tests are real guards (item 5)

Each mutation was one run with the fix or rule undone; the file was restored after (0 sites left).

| Mutation | Result |
| --- | --- |
| the loop wrap is a cut again (the wrap line removed from `AfterPose`) | `AWrappedIdleClockStepsTheSpraysAcrossTheSeam` fails: "a step across the seam is the same step as any other (differs by 3.400)" |
| menu Auron keeps his second arm (`MenuDefault` gives c003 nothing) and a menu figure gets no chains | 8 of 34 fail. The lane's five: `AnAuronFigureCutsTheArmTheGameHides`, `APooledInstanceIsShownWholeAgainForAnotherCharacter`, `APartyMemberStagedWholeGetsTheSameCutsAndReturnsWhole`, `PartsMaskFollowsTheFieldThenTheGame`, `AMenuFigureKeepsTheWeddingFeathersAsTheFieldDoes`. Three of this review with them: `EveryPartyModelCutsWhatItsFieldCharacterHasHidden`, `TheCensusNamesAFigureThatCutsAnotherPartThanItsRule`, the wrap test. `AnOutfitFigureIsNeverCutPartly` passes, as it should |
| one allocation added to `AfterPose` and one to `PartsMask` | the two allocation tests fail (2 of 2): "allocations on this thread, each time it runs" |

The hold's mutation (03:23:43): the party's frame removed, every member back on its own fit. The two frame
tests fail (2 of 2): `EveryFigureIsSizedByTheSameRuleAndNoneIsClippedByItsCell` and
`TheFrameCensusNamesAFigureTooTallForTheOthersAndOneClippedByItsCell`.

## The census (chooser against field)

- In the player: `--picker-models` fails the picker self-test when a figure cuts other parts than its rule, and
  since the hold when a figure is over 1.3x the median height, is clipped by its cell or is not on the party's
  one frame.
- First pass, on x-boss (hidden, one at a time), developer save 82,
  `--party=00010203040506ff --picker-models --mute`; PASS in all three, and "census 7 figures, 7 agree, 0 on the
  menu rule" on each of the 5 pages:

| Run | Log | Look |
| --- | --- | --- |
| field outfits | 20261218-014308-3206289 | Remastered (F7 switches) |
| wedding Yuna (`--yuna-outfit=wedding`) | 20261218-014420-3274101 | Remastered |
| Classic (`--look=classic`) | 20261218-015815-3989883 | Classic (pinned) |

- The world side of the census: slots 0-6 are c001, c002, c005, c007, c006, c003, c004; c003 hidden 1,
  applied 1 (its model 1 submeshes cut); the others none; the two NPCs in the room (n069, n226) hidden none.
- In EditMode: c001-c008 under six field masks each, and under the game's rule with the member out of the room.

## Checks (numbers)

First pass:
- `tools/unity.sh check`: FFXU compile ok (01:02:30, on the runtime code as committed; the later commits are
  tests and whitespace, compiled by the test runs).
- `python3 -I tools/check-test-filter.py`: ok.
- The brief's filter on the reviewed head of the first pass a7af56f9a: 367 tests, 360 passed, 0 failed, 7
  skipped (02:19:29, 21.2 s). The same filter after the merge and fixes, before the last two tests: 365, 358, 0, 7.
- `MenuFigureTests` and `ClothSideTests` with the two allocation tests: 36 of 36.
- Player build from the review's runtime code: built 01:43:07 (the same runtime as that head).
- x-boss cleaned after each chain (01:45:45, 01:59:17).

The hold, on 027e3cf15 unless said:
- The brief's filter: 370 tests, 363 passed, 0 failed, 7 skipped (04:07:24); in it `PartyPickerTests` 62 of 62
  and `FloatSortGuardTests` 3 of 3. On 2d1daf7fc the same filter had one failure, lane B315's rule test against
  the census's `List.Sort`; 027e3cf15 is that fix.
- `python3 -I tools/check-test-filter.py`: ok (03:27:15). `tools/check-privacy.py`: clean at each commit.
- Native plug-in rebuilt (03:36:48-03:39:32) and installed; player build 03:39:32-03:41:22.
- Seven x-boss runs, all PASS (part 5). x-boss cleaned at 03:49:34 and after the last chain: no run folder left.
- Not run: `tools/unity.sh check` on the hold's head (the test runs and the player build compiled that code), the
  sweep, a battle (F1's path), the full EditMode suite, a Classic run with the wedding outfit pinned by
  `--look=classic` (the stills switch the look inside one run instead).

## Lock waits

Logged step by step in the main tree's `.scratch/build-waits/menu-model-fixes.md`. The long ones of the first
pass: the compile check 14 min 42 s queued; the brief's filter 11 min 4 s of wall for 16.5 s of tests; the build
11 min 22 s; the allocation tests' mutation run about 4 min queued. Two short runs were my own test's growing
pains, a compile error (44 s) and its failing first version (1 min 34 s). One queue wait ended in a tooling
error, not a run: `tools/shared.sh` line 135 read a slot holder's `/proc/<pid>/cmdline` as that process exited
(02:06:22) and the command exited 1 (follow-up 7); the re-run passed.

The hold: no wait over 6 and a half minutes. The picker tests before the build took 6 min 29 s of wall for 16 s
of tests (the queue); the party-frame mutation 1 min 23 s; the brief's filter 2 min 9 s and 3 min 19 s of wall
for about 30 s of tests. The rest was short: five runs of my own growing pains between 02:52 and 03:30 (1 to 4.5
minutes each).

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
- The before-and-after stills were taken with a check's close-up, which crops the head, and the report did not
  say so: in them the lane's own fix cannot be seen.
- "Check and the filter last ran 12 commits earlier" than the head the report names.
- The report calls the formation screen a figure path; it is a 2D list and draws no figure.
- Smaller: a second bone driver per member; the live mask taken from the first actor in dictionary order; a
  dead helper left in `RetargetClipPose`; a doc line at column 0 inside a list.

The reviewer, in the hold: I passed the lane's stills on the log lines without looking at the figures; the lead
caught it. My first party frame never took effect (NaN start; caught by the new tests at once), two tolerances
of the new tests were short, and my census broke lane B315's float-sort rule (caught by the brief's filter).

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
6. The chooser's worst open frame (60-85 ms in the first pass, 38-42 ms in the hold's runs) is not the picker's
   own work (at most 5.9 ms): find whose it is, and measure render thread and GPU for the open.
7. `tools/shared.sh` line 135: the slot wait dies when a holder exits while its cmdline is read (for the
   build-tools owner).
8. An F7 press while the chooser is open was not run.
9. `--picker-closeup` names the model as the Remastered look shows it (`c121`), so it does nothing in Classic.
   If a Classic close-up is wanted, the knob should take the game model.
10. Classic, wedding Yuna from behind: a dark fragment shows through the back of the skirt near the hem on the
    Status page. The fit line says the lowest bones of the wedding model are 9.96 below her soles on every page
    (all bones 25.15 against 14.86 feet to head), which no other member has; my guess is the feather chains.
    Compare with the field from behind in Classic and find whether it is a feather tip or a heel.
11. For the owner: which member sets the one frame. Now it is the tallest (nobody can be cut, by construction),
    so against build 236 Yuna is drawn 16 % smaller, Wakka 30 % and Rikku 36 % smaller, Kimahri as before. If
    Yuna should keep the size the owner found "about the right", the reference is the median member (14.54
    here): one line in `PlaceParty`. Then Kimahri is 16 % larger than today (0.08-0.86 of his cell, 0.01-0.89
    under the cursor) and a member at the 1.3x bound still fits.
12. A swap (outfit, HD, X-2) is measured on its own model, so a swap that is the tallest or the widest of its
    party sets the frame for all, and a swap drawn at another scale than its character is named by the census
    (over 1.3x the median), not rescaled. No swap of this party is (wedding Yuna is x1.02 of the median). If
    the frame should come from the standard models only, that needs their sizes without staging them.
13. Under the cursor every figure's feet come down to 0.00-0.01 of the cell (0.07-0.08 otherwise): the focused
    camera's anchor, as B480 left it. The tallest member's head is then at 0.77, and a member at the 1.3x bound
    would reach 0.99.

## Owner check

Your report of 12-18 02:35 is in: the chooser draws the whole party on one scale. In the next build open the
party chooser (triangle). Wakka and Rikku should stand shorter than Auron and Kimahri, their heads in proportion
to Yuna's and Auron's, and everybody's feet on one line. Yuna is drawn 16 % smaller than in build 236, because
the tallest member sets the frame for all. If you would rather have her at build 236's size, with Kimahri 16 %
bigger, say so: it is a one-line change.

With the wedding dress on Yuna (`--yuna-outfit=wedding` on the command line, or a save that has it): she should
be whole in the chooser and as tall as in the party, the feather fringes hanging down both sides of the front
slit, nothing sticking out sideways and no dark gap between them. The chooser shows her front only; the back
feathers (the small white ones at her waist) can be checked in the field, from behind.

With Auron in the party: open the chooser in Remastered and in Classic (F7). Auron should show one sleeve and
one bare arm in the chooser, the same as in the room, on every page. With the wedding dress on, let Yuna stand
through a whole turn of her idle: the feathers hang and swing as they do in the field and do not jump or swing
out once per turn; her legs and boots show. Swap members, change pages, close and open again. In a battle, put a
member with long hair or cloth in the reserve row: the portrait's hair and cloth should move as smoothly as the
ones on the field, not twice as fast.
