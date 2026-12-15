# B417 sweep-midway-confirm: REPORT

Branch `lane/sweep-midway-confirm`.

## Commits and why
- `f2ec167e4` the driver follows the game's cursor. Steps went by frame counts and took any landing as the next
  step; now each waits for the cursor's node, a dead tap is retried, a failed step ends the goal with one notice,
  and the view keeps the pick muted until the cursor moves. No second Confirm.
- `2477a9c06` two nodes a tap when the game repeats keys. A tap is released at the next Unity frame; a frame of
  6+ game updates (67 ms at x3) keeps the key down through FFX's repeat, so one tap moves the cursor 2-3 nodes.
  After a repeat the route is planned on the repeat rule; 4 bounces stop with one notice naming the cause.
- `0ff1a7419` self-test `--grid-long` and `--grid-hitch=MS:EVERY`; dev-tools.md.

## Brief items
1. Waits on the game's state: done.
2. Bounded retry, one toast, card never reopened: 0 of 15 runs reopened it.
3. Fail-first tests: old driver 109 run / 102 passed / 7 failed (`before-final.xml`); now 141/141.

## Checks
- `tools/unity.sh check` -> `FFXU compile ok` (check-7.log)
- `tools/unity.sh test EditMode "SphereGrid|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  -> exit 0, 141/141 (tests-7.log)
- `tools/unity.sh build linux64` -> `Succeeded (0 errors)` (build-6.log)

## Live (x-left headless, developer saves, `--selftest-sphere-grid=upgrade --grid-long --assume-focus`)
| save | x1 | x3 | x3 fps-cap 30 | x3 hitch 80:3 | x3 hitch 80 |
|---|---|---|---|---|---|
| 7 | PASS | PASS | PASS | PASS | PASS |
| 109 | PASS 4 taps | PASS 2 | PASS 2 | 1 of 4 | 2 of 3 |

Save 7: activate #45, move #44->#43. Save 109: move #117->#114, activate #109. Other runs stopped in Browse
with one notice. Worst frame in a sweep: 70-213 ms.

Limit: at x3 with 80 ms hitches a tap lands 2-3 nodes away, where the board cannot predict, so the walk
sometimes gives up cleanly.

## Stills (not viewed)
Five in `.scratch/sweep-midway-confirm/stills/`; logs `.scratch/xleft/20261216-03*.log`.

## Lua
Nothing exposed: C# state machines only.

## Follow-ups
1. Root fix open: a tap lasting one game update. Input is polled once per Unity frame
   (`GameHost` -> `GameInput.Poll`) and the game steps on its own thread, so it needs a per-update key release
   (native bridge or host worker).
2. The harness was not re-run for commit 2 (stubs lack the new planner API).
