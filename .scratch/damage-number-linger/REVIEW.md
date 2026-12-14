land with follow-ups
reviewed head 9a2fe7f44

# Review of lane B330 damage-number-linger

Worktree `/data/projects/ffx-unity-wt/damage-number-linger`, branch `lane/damage-number-linger`. On `611b807a4`
(the review prompt): six fix commits and two docs commits. The last code commit is `d4f153b98` (the build measured
below); HEAD was `f47b4bf26` before this file. Evidence in `.scratch/damage-number-linger/review/` (run logs
`*.steps.log`, `*.summary.txt`, `before1`, `before2`, `beforeE`, `SE`, `live*.log`, `sim_chain.py`, `numbers.json`)
and `.scratch/xleft/` (the lane's runs and the review's).

## Verdict

The rule is right and can land: above ×1 every number runs on FFXU's real clock and a dropped one stays as FFXU's
copy for its ×1 time; a new number of the same text never takes a copy's place; battle end, room change and the look
switch clear everything; the cap retires the oldest copy first; nothing allocates in a steady frame. Four things were
wrong or unexplained, all fixed here with a test that fails at `9a2fe7f44`. The ×8 figure was the clock's hold in
every gap, not a stalled game.

## Findings and fixes

### F1 (important): ×8 at 1165 ms was the clock's hold, not a stalled game thread. Fix `fef73b966`

The implementer's note, relayed by the lead: 190 ms of the ×8 span was a stalled game thread holding the number, as
at ×1. Checked against the logs and the code, it does not hold:

- The ×8 run (`.scratch/xleft/20261214-172632-2624757.log`): `LIFE n=1 ... u=102..122 t=6.398..7.562 span=1165ms
  frames=157 clock=975ms held=190ms updates=20`. Twenty of the game's frames in 1165 ms is one every 58 ms; 157
  drawn frames is 7.4 ms each.
- The host logs every update over 100 ms (`ffx-host: hitch: update U took N ms`; `ffx-host/src/hitch.rs`,
  `DEFAULT_MS = 100`). That log's hitch lines are updates 72 (778.5 ms), 74 (173.5) and 75 (155.6): all before the
  battle, none between u=102 and u=122. The game thread did not stall while the number was on screen.
- `PopClock.Tick` at `9a2fe7f44` adds ticks only while the time since the newest update is under a fixed 0.05 s.
  With the game's frames 58 ms apart and a drawn frame every 7.4 ms, the last one or two frames of every gap were
  held: 8 to 13 ms of every 58, which is the 190 of 1165 (16 %).
- The earlier ×4 run (1253 ms, 301 held; `20261214-164204-1604435.log`) reads the same way: `u=129..153`, hitch
  lines only for updates 39, 41, 42 and 44. No update over 100 ms there either; the same rule holds the clock
  whenever the game's frames come slower than 50 ms apart or unevenly.

Fix: the hold follows the game's pace. `PopClock` watches every frame (`Place` calls `TickPops` always now, numbers
or none, so the first number of a battle finds the pace known) and remembers the longest gap between two updates: a
longer one is taken at once, a shorter one wears it down by 0.05 s a second of them (a burst of updates wears it for
milliseconds, a game settled at a faster pace brings it down in about a second), a gap over 0.25 s (a stall, a
pause, a load) is not learned. The game counts as stopped after `Hold` (0.05 s) or twice that gap, whichever is
longer: about 0.1 s at ×8, the 0.05 s of before at ×1 to ×4. The allocation count still counts only frames with a
number.

Tests (`BattlePopLingerTests`, a rig that hands the game's frames over as at ×8: 57 ms apart, 13-14 ticks each, 134
drawn frames a second):
- `AtX8TheGamesSlowFramesDoNotHoldTheNumbers`: 0.8 s of frames must run a number's clock 24.0-24.4 ticks. At
  `9a2fe7f44` (before1, before2) it ran 22.4; now 24.2.
- `AtX8ABurstOfUpdatesDoesNotMakeTheClockHoldTheFramesAfterIt`: five updates in a row, then the same 24.0-24.4.
  Fails at `9a2fe7f44` (before2).
- `AtX8AStoppedGameStillHoldsItsNumbers` (guard): a game that stops still holds after at most twice its frame (3.6
  ticks), and then not a tick more. Passes before and after.

Live, on the review's build `d4f153b98` (x-left, windowed, `--exclusive`; a headless browser held 13-15% of the
box's GPU throughout, so the tool waited its 30 s and started anyway):

| speed | span | clock | held | updates | maxGap | the lane's build: span / held / updates |
| --- | --- | --- | --- | --- | --- | --- |
| ×1 | 937 | 928 | 9 | 25 | 210 | 986 / 23 / 27 |
| ×4 | 1069, 1088 | 961, 985 | 108, 103 | 14, 13 | 217, 210 | 1014 / 55 / 25 |
| ×8 | 1104, 1155 | 992, 1008 | 112, 147 | 13, 14 | 240, 280 | 1165 / 190 / 20 |

(ms; the first number of the battle; two runs each at ×4 and ×8; all PASS.)

- The number's own clock is about a second at every speed (928-1008 ms), as in the lane's runs (947-975).
- The spans at ×4 and ×8 did not fall below the lane's, because the runs are not comparable: the game's updates
  came 78-85 ms apart over the number (13-14 of them; 25 at ×4 and 20 at ×8 in the lane's runs), and the game's own
  loop printed 426-758 ms a frame (its `Framerate` lines) against 366-542 in the lane's ×8 log. What the fix removes
  is the hold in every gap: under the fixed 0.05 s a run like these would have held about 13 x (85 - 50) = 0.45 s
  more at ×8 (computed from the `LIFE` fields; not measured, the lane's build was not rerun).
- Every run has a gap of 210-280 ms between two of the game's updates (maxGap), at ×1 too (210 ms). I read it as the
  self-test's own screenshot: `BattleDamageSelfTest.Capture` takes a GPU read-back, encodes a PNG and writes the
  file on the main thread while the number is on screen (the `saved ...png` line falls between the number's first
  frames). The `held` 103-147 ms at ×4 and ×8, against 9 ms at ×1, fits that one gap: the clock counts at most
  `Step` (0.1 s) of a frame and holds a gap longer than twice the game's usual frame. How the 210-280 ms split
  between frames was not logged. A span above ×1 measured by this self-test therefore carries about 0.1 s that a
  battle has not.

### F2: numbers were matched from the newest, against the rule. Fix `d4d2353b8`

The game's list is the oldest first, but `TrackNumbers` visited it from the newest drawn pop. A new number of the
same text as an older one, both first read in one snapshot at a speed (a multi-hit), took the older number's pop and
its clock, and the older number started a new one: the two labels swapped rise and fade (up to one host frame of
clock at ×8). Now the oldest number takes the oldest pop of its text that can be it, first. Test
`TheOldestOfTwoNumbersOfOneTextKeepsItsOwnClock`: at `9a2fe7f44` the oldest drawn read 1.0 for 2.5 ticks. The rig
gained `Update(read: false)`, `Read()` and `Frame(dt)`.

### F3: at ×1 a number the game still lists at its life was drawn. Fix `20a99a038`

The game unlinks a record past its life, so it lists a number once more at age 30. The rule "age 0 and past its life
are not drawn" was applied only when no drawn pop continued the number, so at age 30 the pop continued it and drew
it one more update: at ×1 and below that is a change from before the lane (the last of the fade a game tick longer,
and counted in the stack). The rule now comes first, for every number. Tests
`AtX1ANumberTheGameStillListsAtItsLifeIsNotDrawn` and `BelowX1...`: drawn at `9a2fe7f44` (before1, before2).

### F4: under the game's own menu the numbers aged unseen. Fix `b42042b24`

With the snapshot's `EscMenu` set the battle screen is not drawn and the numbers are not read, but the real clock
went on ticking (the game keeps handing frames over), and the ticks went to the numbers in one go when the menu
closed: at ×4 a copy came back 15 ticks older after half a second. Now the numbers are timed only while the
battle's screen is shown (`_popTimed`); they come back from the menu's last read. FFXU's own Esc menu (Pause) stops
`Place` altogether and always held. Test `UnderTheGamesOwnMenuTheNumbersHold`: fails at `9a2fe7f44` (before1,
before2).

### F5: the self-test could not tell a stall from the hold. Fix `72812630a`

The `LIFE` line gains `maxGap=<ms>`, the longest time between two of the game's updates over the number's life:
with it a span over the number's clock is one long gap (a stall or a hitch) or many short ones (the hold). The `NUM`
line gains `ef=<World.EventFrame>` for follow-up 1. The class doc said `held` was "a paused or stalling game"; it
now says what it is.

### F6: 240 B in a steady frame at ×8. Fix `d4f153b98`

Both first style writes of a new label are now made where the label is made. Test
`ANewLabelsFirstPlacingAllocatesNothing`: without the two writes the label's first placing allocates (beforeE: 1
block).

## The lead's question: 4096 B in one frame and 240 B in a steady frame at ×8

Measured in EditMode with the player's counter (`AllocCounter.TotalBytes()`, all threads), one new `Ui.Label`:

| step | bytes |
| --- | --- |
| `new Label` (made, with its class) | 2352 |
| its first style write (`opacity`) | 896 |
| the first write of `left` | 240 |
| text, show, hide, `top`, and every later write | 0 |

- 4096 B in one frame: a third number's label was made (the Label, its first style writes, its text and pop). It is
  one-time per pooled label and the pool is bounded (the game's numbers and at most 32 copies, reused), and it
  lands in a frame the count already calls `changed`. Acceptable.
- 240 B in one steady frame: that label's first `style.left` write, which falls in the frame after the one that
  made the label (its first placing). Also one-time, not per frame: the other 158 steady frames read 0. So
  acceptable, and fixable: `d4f153b98` pays both first writes in the frame that makes the label.
- The lane's sentence "a label's first hide costs 240 B once" is not what my EditMode measurement showed: there
  a hide (a `display` write) cost nothing. The review's live runs show `changed=1 bytes=480` at every speed:
  the frame both numbers end in, where `Ui.Show` writes `display` for the first time on two labels, 240 B each by
  the lane's measurement. That is a `changed` frame, once per label, not a steady one. The docs now say it.

Live on the review's build: every steady frame reads 0 B at ×1, ×4 and ×8 (108, 125-126 and 132-134 frames).

## Read and found right (no change)

- A lingering copy is never matched: a pop must be `Live` to continue a number; a new same-text number gets a pop of
  its own and stacks over the copies (`Above` counts the older ones of the battler, copies first, then the game's
  order).
- Clears: `!World.Battle`, `BattleEnd.Open`, a map or level change (every number), a look revision (the copies).
- The cap: copies sorted the oldest first, retired from the front; `CopiesAreCappedWithTheOldestGoingFirst` covers
  97 hits.
- Strings only on a value, word or digit change; pops pooled; the lists keep their capacity (64).
- At ×1 and below the rise and fade formulas are the lane's old ones (compared line by line); `OnClock` is false
  there. The one change at ×1 is fix B (a number listed at its life is not drawn, as before the lane).
- Pause (FFXU's Esc menu, `Pause.Blocking`): no `Place`, no host frames: the numbers hold and resume.

## Checks

- `tools/unity.sh check`: ok at every fix commit; on the last code tree `d4f153b98` (SE) ok.
- `tools/unity.sh test EditMode "BattleHud|BattleDamage|BattleUi|Pop"` on `d4f153b98`'s tree (SE): 146 run, 146
  passed (138 of the lane, 8 of the review). Not rerun after the two docs commits (docs only).
- Fails before: at `9a2fe7f44`'s `BattleHudView.cs` with the review's tests (before2), 6 of 32 fail: the tests of F2,
  F3 (×2), F4 and F1 (×2); the stopped-game guard passes. F6's test: beforeE.
- `tools/unity.sh build linux64` from `d4f153b98`: Succeeded (0 errors), synced to x-left.
- Live `BattleDamageSelfTest` at ×1, ×4 and ×8: the table above; five runs, all PASS, `log-scan: ok` with 0
  exception/error lines each.
- `tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 self-checks PASS, 3 exact map/update matches.
- Both boxes cleaned (`--host x-left clean --all`, `--host x-boss clean`).

## Follow-ups

1. Same-text numbers that arrive within one host frame at ×8 share a label: a new one takes the pop of a same-text
   number that expired in the same gap (`Pop.Continues` cannot tell them apart without the game's ticks between two
   reads). `sim_chain.py`: 31 labels for 60 hits, each visible its full 0.80 s, none left invisible. The new `NUM`
   lines show `ef` moving between updates (×4: 280, 282, 285, 307 at updates 118, 119, 120, 125; ×8: 243, 261 at
   121, 123); whether it is the game's tick count was not checked on the native side.
2. A hitch frame that brings an update costs a number up to `Step` (0.1 s); at ×1 the game's own number catches up
   instead. The self-test's screenshot (a longest gap of 210-280 ms inside every measured span) shows it as 103-147
   ms of `held` at ×4 and ×8 against 9 ms at ×1: the shot after the number's life, or a switch to skip it, would
   make spans above ×1 comparable with ×1.
3. A copy stays listed, at opacity 0, until the game's next update after its clock reaches its life: up to one of
   the game's frames of a measured span is invisible (25-45 ms at ×8 in these runs). Retiring it in `TickPops`
   would take it out of `span`.
4. A label's first hide costs 240 B (the first write of `display`), once per label: it could be paid where the label
   is made, like `d4f153b98` does for `opacity` and `left`.
5. The implementer's: the status line, the Sensor box, the Overdrive windows; ×16, the Classic look live and an
   IL2CPP player were not run (nor here).
6. The ×8 span in the lane's conditions (game frames 58 ms apart) was not measured: the box was shared in every
   run of this review. The tests cover that pace (0.8 s of 57 ms frames: 22.4 ticks before, 24.2 after).
7. `ThePlayersAllocationCounterSeesTheNumbersCodeAllocateNothingOnceBuilt` read 32 B in 1 of 29 frames once in the
   first run at `9a2fe7f44` (the counter covers every thread of the editor); it passed in the eight runs since.

Owner check: try in build NNN: a battle at ×2, ×4 and ×8: damage numbers stay about a second, as at ×1; a new one
stacks over the old; Esc holds them; they go at the battle's end.

Left in `.scratch`: `damage-number-linger/review/` (run logs and summaries, `rv-tests.sh`, `rv-commit.sh`,
`rv-live.sh`, `rv-live2.sh`, the live logs, `sim_chain.py`, `numbers.json`, the edit scripts and the two saved copies
of `BattleHudView.cs`), `xleft/` logs of the lane and the review, `sweep/` of this review.
