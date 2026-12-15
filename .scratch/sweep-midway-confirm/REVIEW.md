land with follow-ups
reviewed head 543b2ea37

# Review: B417 sweep-midway-confirm

Independent review and fix of lane B417 (implementer head 007d9f921), branch `lane/sweep-midway-confirm`.
No image was opened; every statement about a picture below comes from code and run logs.

## What was reviewed

- `ffxu-dev` merged first: b3a00652a (ffxu-dev at db71ffeb5, 135 commits). No conflicts; the merge differs
  from `ffxu-dev` in the lane's 8 files only (+1396 / -75).
- Lane code read in full: `SphereGridDriver.cs`, `SphereGridPlanner.cs`, `SphereGridView.cs`, the
  `SphereGridSelfTest.cs` upgrade sweep, `GameInput.cs` tap pacing, the tests in
  `SphereGridUpgradeTests.cs` / `SphereGridViewTests.cs`, the brief, `docs/dev-tools.md`.
- Two review commits on top of the merge: 6fd6b8e5b, 543b2ea37. Reviewed head is 543b2ea37.

## The lead's question: the confirm card in still 04

It is the move's one expected confirm. It is not a second one partway.

- The game's "Confirm Move? Yes/No" is panel 11 (`SphereGridPanel.ConfirmPanel`, mode `ConfirmMove`). It
  opens only when the cursor rests on a node the game will move to.
- The lane's still `x3-109-04-sweep-running.png` was taken 1.2 s after the sweep began, on whatever screen
  the game was on then. The self-test took it without looking at the screen.
- The log of that run (`.scratch/xleft/20261216-031221-1113400.log`) shows the walk reaching its target
  before the shot: update 359 `panel=11 ... cursor=0 ... chrNode=114`, and the driver answering the card at
  update 363. The route is #109 to #114: the card is on the destination.
- The banner read "Step 1/2 - Moving to #114" because this sweep has one move op and then one sphere use;
  the game keeps the step banner up until the confirm is answered.
- Over the lane's 15 run logs (`review/cards.sh`): every passing run has exactly one card, at the move's
  destination (#43 on save 7, #114 on save 109); every clean stop has none.

The defect was in the self-test, not the driver: a still titled "sweep running" could show the game's
confirm card. Fixed in 543b2ea37 (below).

## Brief met

- No run of the lane's or mine ever asked "Confirm Move?" on a node a move only passed.
- At every speed x1-x4, with 30 fps caps and 80 ms hitches every third update, save 7 and save 109: 12/12
  PASS in this review's live matrix (table below).
- Characters: only Tidus is live-tested (both developer saves are Tidus). Other characters are covered by
  the driver's unit tests only. Follow-up 2.

## Findings and fixes

### Fix 1 (6fd6b8e5b): a back-out the game ignores was never bounded

- Found in `StopGoal` (`SphereGridDriver.cs`). After a goal gave up it tapped Cancel per screen and No on
  the yes/no card, once per frame that offered a key, with no count. Stops are never timed out and the
  input hold is not released while a stop is pending, so a game that ignored Cancel kept the driver
  tapping for ever: a stuck state with no notice.
- Fix: `MaxBackOutTaps` (12) and `_backOutTaps`, through `BackOutTap`. After 12 unanswered taps the goal
  ends where it is with the notice that says why (`... (the grid was left asking for a pick; Cancel leaves
  it)`), one trace line, Browse. The count resets in `Cancel()` and at each new stop.
- Also in the commit: the retry trace said "try 5 of 4" on the last tap; it now counts from the first.
- Test: `DriverSweepEndsWithOneNoticeWhenTheGameIgnoresTheBackOut` (fake knobs `SwallowCancel`,
  `SwallowedCancels`). Fails first on the code before the fix:
  `review/tests-failfirst.xml` (1 run, 1 failed) - "the goal must end when the game ignores the back-out;
  notice:" `Expected: False But was: True`, trace ending "stopping: Game did not respond to input".

### Fix 2 (543b2ea37): the self-test could not tell a partway confirm, and mislabelled still 04

- Found in `SphereGridSelfTest.cs`. The check passed or failed on the end state (notice, mode, locks) and
  never counted confirm cards, so a card reopened partway that the driver later recovered from would have
  passed. That is why the still was the only sign.
- Fix: `SphereGridConfirmCards`. It takes the sweep's move targets, watches panel 11 every frame and logs
  each card with its node. The "upgrade sweep finished" line now carries `confirmCards=N/M` (cards against
  move ops) and `strayCards=K`. Any card on a node no move goes to, or a second card on one target, fails
  the check with the node named.
- Same commit: still `04-sweep-running` is taken only while the game is on a cursor walk. If it is not on
  a walk when the shot falls due, the still waits up to `WalkShotWaitSeconds` (4 s), then is named for
  the screen it shows (`04-sweep-<screen>.png`).
- Tests: `SelfTestConfirmCardsCountOnePerMoveTargetAndFlagAnyOther` (one card per target passes; a card on
  a passed node and a second on one target are stray, first node remembered) and
  `SelfTestMidSweepStillIsTakenOnAWalkOrNamedForItsScreen`. `docs/dev-tools.md` updated.
- Not proven by a behavioural fail-first run. The defect was a still that could show a confirm card under
  the wrong title; the tests pin the new behaviour, and my first version of `Observe` was wrong (it
  reported a card when nothing opened) and the new test caught it (gates-2: 143/144).

### Driver safety (checked in code, no change needed)

- Cursor waits are bounded: `MinCursorSettleUpdates` / `MaxCursorSettleUpdates` (60 game updates) per
  step, 4 retries of a dead tap, 20 s per single goal and 120 s per sweep counted from the last progress.
- Taps are update-paced with wall-clock caps in `GameInput` (0.25 s base, 2.0 s hitch cap), so a key is
  never held for an unbounded time.
- `SphereGridView.Pump` cancels the driver and releases the auto input when the grid closes or is blocked
  (room change, battle, menu close); Esc runs the same `Cancel()`. Every one of the 12 live logs has
  "own input let go by the Sphere Grid" once and `goal ended ... mode=Browse`.
- Idle: `Tick` is called with the board and panel already read; strings are built only on events (`Tracer`
  goes to `Debug.Log`), nothing per frame while the driver waits or the grid idles.
- `--grid-long` and `--grid-hitch` are read in the self-test only, default off. A normal run never enters
  that code.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (review/gates-3-check.log, 53 s).
- `tools/unity.sh test EditMode` with the filter at the end of this file: 144/144 (review/gates-3.xml).
- Privacy check clean on both commits and on this file.

### Live (x-left, headless, player built from 543b2ea37, native rebuilt and installed)

Lane self-test `--selftest-sphere-grid=upgrade --grid-long` (+ the hitch flag where named), developer
saves, one confirm card per run on the move's destination, 0 stray:

| Run | Result | Card at | Re-planned after a repeat | Worst frame |
|---|---|---|---|---|
| x1-7 | PASS | #43 | 0 | 183 ms |
| x3-7 | PASS | #43 | 0 | 104 ms |
| x1-109 | PASS | #114 | 0 | 72 ms |
| x3-109 | PASS | #114 | 3 | 81 ms |
| x2-7 | PASS | #43 | 0 | 78 ms |
| x4-7 | PASS | #43 | 0 | 87 ms |
| x2-109 | PASS | #114 | 0 | 73 ms |
| x4-109 | PASS | #114 | 5 | 89 ms |
| x1-7-cap30 | PASS | #43 | 0 | 86 ms |
| x3-109-cap30 | PASS | #114 | 0 | 90 ms |
| x3-7-hitch80x3 | PASS | #43 | 0 | 179 ms |
| x3-109-hitch80x3 | PASS | #114 | 4 | 176 ms |

Every run: `confirmCards=1/1 strayCards=0`, one "own input let go by the Sphere Grid", goal ended in
Browse with "Sweep complete: 1 activated". No clean stop happened in this matrix; that path is covered by
the lane's 4 stop runs (0 cards) and the EditMode stop tests.

## Follow-ups

1. Root fix for repeated keys: a tap should last one game update. FFX repeats a key held through 6 or more
   game updates, so one tap moves 2-3 nodes under long frames; the driver copes by re-planning from where
   the cursor is. Under about 180 ms frames at x3 the walk is a near-random walk and gives up cleanly (the
   lane: 1 of 4 and 2 of 3 passes at x3 and x4 on save 109).
2. Test coverage: the longest walk the developer saves afford is 3 nodes (save 109) and 1 node (save 7);
   other characters were never live-tested.
3. For the lead, not this lane: the `upstream/ffx-rust` and `upstream/gd-ffx` clones vanished from this
   worktree at 03:30 on 2026-12-16, during this session and from no command of mine. I recreated them the
   way `tools/wt.sh new` does (shared clones at the pinned commits) and the worktree is clean. A native
   build refuses without them; other worktrees may be hit too.
4. Pre-existing, player-driven: Esc or player input on the move-target screen leaves with the cursor's card.
5. Not observed in 27 runs, unverified: a Confirm held through a long frame could be repeated by the game
   in the same way as a direction key. `confirmCards` would now catch a second card.

## Evidence

`review/` under this folder: gates, fail-first xml, build and sync logs, `live/` (12 `.out` + `.log`),
`cards.sh`, `live-matrix.sh`, and three stills the lead can open: `stills/x3-109-04-sweep-running.png`,
`stills/x3-109-hitch80x3-04-sweep-running.png`, `stills/x1-7-04-sweep-running.png` (all taken on a walk
by the new rule).

## EditMode filter for the land batch

    tools/unity.sh test EditMode \
      "SphereGrid|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"
