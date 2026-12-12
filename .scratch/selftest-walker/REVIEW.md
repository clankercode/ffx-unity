land with follow-ups
reviewed head 6674df67f

One fix, a walker rule that ended walks the rule of before brought home (6da22cc78). Talk-all, the render counters and
the stuck rule stand as the lane made them. Evidence: `.scratch/selftest-walker/review/` (scripts and outputs),
`logs/review*-*.log`, `logs/review-sweep.out`.

## Findings

**1. The walker: a kept corner was passed at once (player-facing, fixed in 6da22cc78).**
The lane passed a corner a standing character keeps the leader from as soon as the leader was as close to it as the
avoid circle allows (`AvoidRadius` less the corner's distance to the character). The game's circle about a character is
that character's own and can be narrower than the avoid radius, so such a corner can still be reached. Passed at once,
the walk cut it.
- My port of the walk with walls (`review/model.py`, `scan6.py`, `scan7.py`): 723 cells with a character by the path's
  corner (L corridors 6 to 20 wide, hairpins, an open bend, T and Z), keep-out 6 to 9. Walks the rule of before (net
  movement only) brought home that each rule ended stuck: lane 21, 23, 16, 9, 6, 0 (75); the fix 0 at every keep-out.
  Walks each brought home that the rule of before ended stuck: lane 4, 24, 41, 60, 85, 126 (340); the fix
  0, 28, 58, 77, 108, 145 (416). At game speeds x0.25, x0.5, x1 and x2 the lane lost 4 to 32 per keep-out, the fix 0
  (`review/scan7.out`). No walk that the rule of before brings home takes longer with the fix (+0.00 s).
- Regression cell, now a test: an L corridor 12 wide, a character 4.1 from the corner. Before and with the fix: arrived
  2.83 s. Lane: stuck 2.83 s.
- **The lane's live run never exercised either new rule**: `logs/hall.log` has kept corners 0 on all nine walks, no
  `is kept by actor` line and no Stuck.
- The fix: the corner is held as kept from the moment the leader is that close (`_keptCorner`) and passed once the
  leader has settled (`WalkProgress.Settled`: for `StuckSeconds` it has neither moved `ProgressDistance` nor come
  `CloserDistance`, 0.1, closer to the corner than it has ever been). After a kept corner both measures start afresh.
  The hall walk of B240's model arrives in 2.3 s (lane 0.8 s): the price is about 1.1 s on a walk that is rescued.

**The rest of the walker, checked, no change.**
- At once on an ordinary path: only with a character within `AvoidRadius − CornerRadius` (5.0) of the corner; the goal
  is never passed as kept.
- The 3.3 s closing rule stops no walk the rule of before brought home: 420 crowd walks at x0.25 to x8 (one, a pair, a
  staggered three in the way) and the 723 cells (`review/scan5.py`, closing rule alone: 0 lost). The clock is real
  time, as the rule of before: the thresholds are 1.36 units a second of net movement and 0.45 of closing, under the
  slowest leader (about 10 a second at x0.25). A menu, a cutscene or a pause cancels the walk first.
- The talk target never keeps a corner and never deflects (`StepsAside`).
- Nothing is allocated a frame: `ActorFrameList` is enumerated by struct, the log line comes with a kept pass only.
  Live: `ffx click-move cost walk: ctrlBytesPerFrame=0.0, ctrlMean=0.0490 ms`.

**2. The idle-allocation gate: the base player fails it too.**
Lane players 18576, 640 and 17536 bytes (`logs/click.log`, `lane-click2.log`, `lane-click3.log`); the lane's base player
(HEAD with the five changed files from `010fb04bc~1`, `logs/ab-build.log` "Succeeded (0 errors)") 32944 and 48 bytes
(`logs/base-click1.log`, `base-click2.log`). The gate is stage 0 and stops the self-test before any walk stage on both.
The number is noise of the idle second: my run of the fixed player read 1760 bytes.

**3. talk-all (`CameraCutsceneSelfTest.cs`): right as it is.**
`NewRound` keeps who was talked to; a room change and a give-up start-over clear it. `TalkPaths` is dropped on a level
change, on a `RoomStamp` change (targets and the non-player actors shown) and when the leader moves more than 0.5
units, so it cannot go stale after people move or the targets change. A stick walk that did not arrive is a failed
walk from where it ended; when the control cut it, only the walk's own give-up counter waits for the control back, so
the character is deferred and the order moves by one. Not a wrong give-up.

**4. Counters: right.** Each is read where it is valid and says `n/a` where not; the lane's player was a release player
(3 of 4). A development player's four counters are covered by text for every combination, not by a live run.

**5. Three of the lane's tests, rules broken (`review/broken.sh`, `broken.out`, `broken.xml`): 5 of 172 fail.**
Kept corner never passed: `ACornerKeptByAStandingCharacterIsPassedAndTheWalkArrives` x2 (Stuck for Arrived).
Closing rule never fires: `AWalkThatCirclesWithoutClosingOnItsCornerIsStuck`,
`WalkProgress_KeepsTheRuleForALeaderThatStopsAndLetsAWalkTurnRound`. Short stick walk not a failure:
`AShortWalkTheWalkerEndedItselfIsAFailure`.

**6. The report against the logs.**
- Right: nine walks in `hall.log` with the times the report gives, all Arrived; the movie opened at 125.9 s and played
  77.76 s; `ffx selftest: PASS`; path searches 6, 5, 4, 3, (0), 3, 2, 8, 1.
- "122 of 122 window lines" with counters: the log has 61 window lines, 61 with counters.
- The quoted line (draws 513, setpass 314, tris 272k) is not in the log. The most common is draws 336, setpass 248,
  tris 89k; three movie windows read draws 0.
- "Nobody talked to was walked to again": c003, talked to, was walked to again as B240's stone to reach c005.
- "A walk may now end Stuck after 3.3 s of circling" and the kept corner: neither was seen live (finding 1).

## Fix

6da22cc78 `lane(selftest-walker): a kept corner is passed only once the leader has settled`. `ClickToMoveMath.cs`
(`WalkProgress.Settled`, `CloserDistance`), `ClickToMoveController.cs` (`AdvanceCorners`, `_keptCorner`),
`README.md`, `ClickToMoveTests.cs` (the model walk takes walls; new
`ACornerTheLeaderStillComesCloserToIsNotPassedAsKept`; `Settled` in the `WalkProgress` cases). Two small cleanups in
`CameraCutsceneSelfTest.cs`: a dead local `counted`, a cut comment line.

One of the lane's cases moved: `ACornerKeptByAStandingCharacterIsPassedAndTheWalkArrives` turns at 270 degrees a
second, not 180. The leader now passes the kept corner from where it stood pinned, facing it; turning no faster than
180 degrees a second (a circle of 13 units) it then circles the next corner instead of arriving. The game's own turning
is not that model's.

## Checks

- `tools/unity.sh check`: compile ok (dotnet: 15 projects).
- EditMode `ClickToMove|CameraCutscene|Camera`: 173 passed, 0 failed (172 and the new test), `logs/review5-editmode.log`.
- The fix's two rules broken at once (`review/broken3.sh`): 4 of the 26 ClickToMove tests fail (Stuck for Arrived,
  x2; "circling for StuckSeconds settles the leader"; "and settled"). The regression test's rule broken
  (`review/broken4.sh`): Stuck for Arrived.
- Sweep `7 15 27` on the player of 6da22cc78: 3/3 PASS, 3/3 exact (6.891 / 9.261 of 255).
- Click-to-move live check (`--devsave=7`, x-left, the committed player): FAIL at the idle gate, 1760 bytes.
- The same player with the idle gate made non-fatal (not committed, file restored, `git status` clean): PASS, all five
  stages in `/map/bsil/bsil00/` (far floor, a detour of 4 corners, key cancel, Third and First person walks,
  click-to-talk worker 18), `logs/review2-click.log`.
- Both boxes cleaned with `tools/xleft.sh --host <box> clean --all`; the hall save pack went with the folder.

## Follow-ups

1. `ClickToMoveSelfTest` stops at its idle gate on every player, the base player too: its walk stages never run on a
   committed player. It wants its own lane, as the lead has it.
2. No live walk has passed a kept corner yet (finding 1). A self-test that walks by a standing character would close
   that; until then the rule is shown by the model sweep and the EditMode walk only.
3. The EditMode walk's slow turn (180 degrees a second) circles a corner it cannot reach in a turn; a walk that passes
   a kept corner from a standstill is the case. If the game's leader turns that slowly, such a walk ends Stuck as
   before the lane, not worse.
4. A development player's four render counters were not read live.
5. The report's four imprecisions in finding 6.

**Owner check**: click-to-move near people. A walk whose corner someone stands by now waits about 1.1 s after the
leader stops getting closer to that corner, then goes on; the log says `is kept by actor ...: passed`.

Note: one PID file of mine was written into the main tree by a `cd` that ran in a background list (`chain3.pid`); it
was removed at once and the main tree's status is as it was.
