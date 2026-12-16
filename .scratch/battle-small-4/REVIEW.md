land with follow-ups
reviewed head a85aeebb4

# B441 battle-small-4: review

Review of lane B441 at `d6b9fa41b` (report commit `a85aeebb4`) by glm-5.4 (medium). Four commits on top of it,
each fix with a test that fails first:

| commit | what |
| --- | --- |
| `bd98da54c` | one measuring label per list and a kept step-down (the layout loop) |
| `3c107b272` | the check after a layout is never skipped (the long name at UI 100 %) |
| `62b8022d7` | no size chosen at a list's first layout |
| `82ed337ea` | the old KO framing rule kept for comparison (test and docs, no product code) |

KO framing needed no fix. The blue sticks are not this lane's change (below).

## Findings and fixes

### 1. A row changed shape on every layout pass for good: fixed (`bd98da54c`)

The lane measured a long name on the row's own label, at whatever size that row showed it. The same name did not
scale alike from size to size (one of 28 letters: 330 px at 22 px, 331 at 18, 344 at 13.5), so the estimate's answer
changed with the size it was asked from, and the answer changes the row's shape, which fires `GeometryChangedEvent`
and asks the fit again. For names no game data has, at UI 85 % and 150 %, a row went from its short shape to its tall
one and back on every layout pass and never settled: on the lane's code the census found 40828 rows in a list that
does not settle (`review/failfirst-oscillation.xml`).

- Fix: one hidden label per list, kept at the full size and no letter-spacing, measures every name
  (`MenuList._measure`, `MenuList.BaseWidth`), so the estimate is one number for a name whatever its row shows; and a
  size the layout found too wide is not given to that name again while the room is the same (`Row.FitFloor`,
  `Row.FitFloorRoom`, `MenuList.FoundInTheSameRoom`, within 0.5 px).
- Tests (5, in `BattleMenuTargetNameTests`): `ANameIsGivenTheSameSizeWhateverSizeItsRowShowsItAt` (3 cases),
  `ANameWiderThanItsEstimateStepsDownOnceAndKeepsTheSmallerSize` (2), `EveryLongNameSettlesInItsFrameAndNothingChangesAfter`
  and `RowsAreRightInTheirFrameAndStillWithNothingChanged`. They fail on the lane's code (`review/failfirst-oscillation.xml`).
- Now: "5851 names, four to a list, at 7 screens, in 11289 ms; 0 rows of a list that does not settle".

### 2. The check after a layout was skipped for good: fixed (`3c107b272`)

With fix 1 alone the lane's own test of the long name still failed at 1920x1080 UI 100 % (`review/stateA.xml`,
`review/lone-longname.xml`), so the cause was a second one. `MenuList.FitIsStale` took a row for "still waiting for
its styles" while the size it showed equalled the size at its last applying. A list shown twice over in one update
with the same size showing (a present that sets one text and at once the same text again) passed as waiting for good,
so the step-down after the layout never came. A trace of that row (`review/probe-fit100.xml`) shows why it matters at
100 % and not at 85 %: room 296.67 px, the game's longest Japanese name (ヘレティック・ヴァルファーレ A) 298.33 px
at 20 px. It stayed at 20 px, wrapped under its cursor, its HP and chips on a third line, the chips past the row's end.

- Fix: the check is told by the size the label shows against its tier's own; `Row.FitShownSize` is gone.
- Test: `ANameTooWideForItsRoomIsOneSizeSmallerHoweverOftenTheListIsShownAgain`. It fails first on `bd98da54c`'s code
  (`review/failfirst-stale.xml`: expected Compact, was Tight). Now the name shows at 18 px, 273 px wide of 297.

### 3. Every row of a new list was first laid out at the two-line size: fixed (`62b8022d7`)

The same trace showed it. At a list's first layout the measuring label was made in that very update and had no style
(resolved size 14); measured with no width, `ChooseTier` answered TwoLine for every row, set right one layout later.
No frame was seen with it (the test host lays out several passes per update), so this is a code-level finding.

- Fix: `BaseWidth` tells an unstyled measuring label by its resolved size, then measures on the row's own label
  (which shows its name at the full size on a new list), and gives 0 where neither has a width; `UpdateRowLabelFit`
  chooses no size until the next layout asks.
- Test: `NoNameIsLaidOutAtTheTwoLineSizeWhileTheListIsFirstLaidOut`. It fails first on `bd98da54c`'s code
  (`review/failfirst-stale.xml`: "row 0: 13.5 px, 36.7 high; ..." for every row).

### 4. KO framing: no defect; the old rule kept for comparison (`82ed337ea`)

- The margin is an eighth of the lying body's size (`TheMarginIsAnEighthOfTheBodyThatLies`): 2.25 for a fighter of 18,
  less for a small fiend, more for a large boss, so every body size gets the same fraction.
- `KoFramingMarginTests` now carries a copy of lane B425's rule and a test that runs both on the same lying fighter
  beside the command menu at three depths under it (`TheRuleBeforeThisOneSteppedAllTheWayBackAndWidenedForTheSameBody`,
  UI 100 % and 85 %). As it was: back 54.00, the view x1.1155 to x1.2350 wider (x1.0640 to x1.1653 at 85 %), the body
  12.30 to 13.62 units clear of the menu (11.73 to 12.85). Now: back 17.79 to 38.29 (15.78 to 33.97), x1.0000, 2.25.
  `docs/dev-tools.md` records the figures where it explains the KO framing.
- Standing fighters: the framing deals with lying bodies only. A standing fighter gets no margin of its own, and a
  step straight back can only move what is in shot toward its middle (the report's first follow-up).
- Framing off leaves the camera alone: the lane's census run with `--ko-framing=off` logs "KO framing off back 0.0
  wider x1.000" for every body. With it on, the same census logs battler 5 "back 10.7 wider x1.000": a step back as
  far as that body needs, no widening.

### 5. The blue sticks are not this lane's change (follow-up for the ragdoll or cloth owner)

The lead saw long straight blue sticks on the KO'd battler in build 213's and the lane's stills, and none in the
"framing off" stills. By pixel script (`review/bluesticks.py`, stills of battler 5 at rest, battle 8,0,0):

| player | thin saturated-blue blobs on the body |
| --- | --- |
| build 213 (`xleft/ko-before/12-census-b5-rest.png`) | x 769-781, y 540-659 |
| this lane (`xleft/ko-after/12-census-b5-rest.png`) | x 695-717 y 550-723; x 644-657 y 567-655; x 649-664 y 673-758 |
| this lane, framing off (`xleft/ko-off/12-census-b5-rest.png`) | x 668-696 y 557-768; x 617-631 y 690-787; x 613-618 y 596-661 |

They are in all three, in the same colour (rgb about 25-33, 49-60, 111-135), at other places because the camera is
elsewhere: with framing off there are more of them, not none. They were there in build 213, before this lane, and
the lane's diff (16 files) touches no ragdoll or cloth code. So they come from the KO'd body itself (a bone or a cloth
chain stretched), not from the camera distance or the near plane. To reproduce: `--devsave=58 --battle=8,0,0
--party=06010500020304ff --selftest-ragdolls --ragdoll-census --ragdoll-shove=1.5 --language=en --assume-focus
--ui-scale=85`.

## Checks

- `tools/unity.sh check`: "FFXU compile ok". `tools/unity.sh test EditMode "BattleMenu|KoFraming|KoBody|Ragdoll|
  QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` on the tree of `82ed337ea`: 129 total,
  128 passed, 0 failed, 1 skipped (`EveryPartyModelKeepsABodyOnEachLimbWithClothWeightless`, needs
  `FFXU_HD_CENSUS_DIR`). `review/final-check.out`, `review/final-tests.xml`.
- Each code commit alone, same filter: `bd98da54c` 127 / 125 passed / 1 failed (the lane's long-name test, fixed by
  the next commit) / 1 skipped (`review/stateA.xml`); `3c107b272` 128 / 127 / 0 / 1 (`review/stateC.xml`).
- Check 1 (the `GeometryChangedEvent` handling):
  - No loop now (finding 1).
  - No per-frame allocation: `SteadyBattleListWithFitLongLabelsAllocatesZero` passes; the re-ask of a settled row
    changes nothing.
  - Handlers: a row's two callbacks are registered once, when the row is made, and never again; the view unhooks
    the part it watched before it hooks the next one (`BattleMenuView.cs:816-818`). Nothing accumulates when rows are
    reused or the panel closes.
  - Name and HP changing in one update: `ARowIsLaidOutRightInTheUpdateItsNameAndHpChange` passes.
- Check 2 (long names, many chips, languages):
  - `ANameTooLongForItsRowIsShownWholeAtTheLargestSizeThatShowsIt`: 1920x1080, 1440x1080 and 1024x768 (4:3), UI 85,
    100 and 150 %: the long name shows at 20 px at 85 % and 18 px elsewhere, whole, with room to spare.
  - `ALongNameKeepsItsRowWhenItsHpAndManyChipsShow`, `EveryTargetNameIsShownWholeWithItsHpAndStatusChips` (2 cases):
    pass.
  - Japanese: `EveryFiendNameInEveryLanguageFitsWholeInATargetRow` over 8 languages, 262 to 266 names each. In Japanese
    264 names, 261 at full size by estimate; the three others show at 18-20 px. Across all languages "3 shown smaller
    than full size at some scale".
- Check 3 (KO framing): as in finding 4.
- Live (layout code changed): player built from the tree of `82ed337ea` (as `46c04323d` then), `--devsave=82 --mods --assume-focus --language=en
  --selftest-battle-ui-small`, x-left's window 1861x1024, at UI 150 % (twice), 85 % and 100 %. Four runs, each
  "ffx selftest: PASS (selftest-battle-ui-small: all 5 battle-ui-small stills captured and verified)", exit 0, 0
  "Layout update is struggling" lines, no exception. Logs `review/tn150-r1.log`, `tn150-r2.log`, `tn85-r1.log`,
  `tn100-r1.log`.
- The stills, by pixel script (the lane's `row-pitch.py` and `staged-rows.py`), first row of the Target list, the
  long-name one:
  - UI 100 % (`review/live/tn100-r1.png`): list x 52-444, row 48 px tall; name 229x17 px, its HP 203x12 px under it,
    the chips on the name's line at x 340-411. All inside the list.
  - UI 85 % (`review/live/tn85-r1.png`) and 150 % (`review/live/tn150-r2.png`): name, HP and chips in boxes identical
    to the lane's own stills, pixel for pixel in place. The review's fixes changed nothing there.

### Pictures for the lead

This reviewer reads no picture. To look at, under `.scratch/battle-small-4/review/live/`: `tn100-r1.png` (the case
that was broken: one name line, the HP under it, the chips beside the name), `tn85-r1.png`, `tn150-r2.png`.

## Follow-ups

The report's three, kept:

- Standing fighters get no margin of their own (a step back drops nothing that is in shot).
- Three Japanese names show at 18-20 px.
- A row may show its old chips for one frame if the panel skips a layout.

From the review:

- Several fighters KO'd at once: the margin and the widening limit come from the first lying body's `rig.Size`. A
  large boss that lies down behind a small fiend gets the small one's margin. Take the largest body down.
- The blue sticks on the KO'd battler (finding 5): for the ragdoll or cloth lane, not B441.
- The estimate is optimistic about letter-spacing (at the 20 px tier a measured name is 0.98 px narrower than at
  22 px where the estimate takes 8.1 px off), so a long name often takes one step down after the layout: at UI 100 %
  1920x1080 the longest Japanese name shows at 18 px where the estimate allowed 20. Either correct the term or accept.
- A UI-scale change with long names in the list settles over more than one layout pass. It is bounded (the census
  finds none that never settle) and prints no error.
- `MenuList._measure` is a child of `Root`. A list that indexes `Root`'s children by row must not turn on
  `FitLongLabels`; none does today.
- Under a hidden strip root the chips keep `display: flex` (from B424, not this lane).
- The self-test's staging flips a row's text (X, then the name) at each present; that resets the kept step-down
  and costs one extra layout pass. Harmless, but it makes the self-test a slower judge than the game.

## Not verified

- Pictures: none looked at, only pixel scripts.
- Frame cost of the fit in a live battle: not measured.
- KO framing live: not rerun by the review (no framing code changed); the figures are from the EditMode test and the
  lane's census.
- 1920x1080 at UI 100 % live: x-left's window is 1861x1024, so that size is covered by the EditMode test only.
- One process note: the fourth live run (UI 100 %) was started without recording its PID (a shell slip: the
  backgrounded chain took the variable with it), so I waited on the run's own exit line in its output file. No
  process was killed.

## Owner check

In a battle with a long enemy name (Japanese: ヘレティック・ヴァルファーレ; English: the longest your game shows), open
the Target list at UI scale 100 %, then 85 % and 150 %: the name is whole on one line (smaller than the other names if
it must be), its HP is under it, its status chips are on the name's line and end inside the list, and no row changes
shape by itself. Then KO a fighter beside the command menu: the camera steps back until the body lies clear of the
menu without widening the view. With several fighters down, the gap is set by the first body that lay down (known).

## Evidence

`.scratch/battle-small-4/review/`: `final-check.out`, `final-check.log`, `final-tests.log`, `final-tests.xml`;
`stateA.xml`, `stateC.xml`; `failfirst-oscillation.xml`; `failfirst-stale.xml`, `lone-longname.xml`;
`probe-fit100.xml`; the four live logs and stills in `live/`; `bluesticks.py`, `live-diff.py`, `staged-rows.py`
output above; `build/states.py` (how the two earlier file states were built for the separate commits).
The four commits were re-created once with the same trees, to drop one figure from the first commit's
message that its evidence file does not hold (first SHAs: bfbedb090, cc8ba7f39, c060808dc, 46c04323d;
`git diff 46c04323d 82ed337ea` is empty). Every check ran on the trees, which did not change. The review's
folder on x-left (`ffxu-runs/battle-small-4-review`, 378 MB) is removed; developer saves only were used.
