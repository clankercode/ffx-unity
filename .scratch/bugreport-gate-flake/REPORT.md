ready b87ac6cec

# B567 bugreport-gate-flake

**Cause (measured first).** Every report's longest frame was its quick save's "Quick saved" toast
frame (9.6-14.6 ms of work on x-boss, 16.1-20.8 on quiet x-left); the boxes added what is not the
report's: x-boss's 4-core quota (an 18.3 ms key frame whose main thread ran 5.6), x-left's 5.5-13 ms
waits for the job system's workers.

**Changes** (5c8506def, 93be44b71; `tools/release.sh` untouched)
1. A report's quick save raises no toast and no picture (the report's toast says it).
2. The gate reads the main thread's CPU time per frame (thread clock; Linux). Without the clock: the
   profiler's figure less B140's hold, as before.
3. The always-on `ffx pc-menu bug_report frames:` line also names the frame with the most time by the
   clock, when that is not the gated frame.

**Checks.** `tools/unity.sh check`: compile ok. EditMode `PcMenu|UiOrder|BugReport|BoxHold|QuickSave`:
209 passed, 0 failed (7 new). 5 runs per box with the final player, untraced as the release check;
`key / longest_ms (CPU) / wall`:
- x-boss: 4.93/7.75/8.10, 4.54/5.66/5.88, 4.35/6.29/14.32, 5.13/10.64/13.87, 5.72/6.67/6.90
- x-left (--exclusive): 7.46/14.22/14.56, 7.36/10.93/11.50, 7.44/10.84/11.88, 7.77/11.69/11.73,
  7.60/11.54/13.34
All 10 pass the 18 ms gate (before: x-boss 9.8-12.0; x-left 16.1-20.1, 4 of 8 runs over). 5 traced
runs per box pass too.

**The lead's questions**
1. Thumbnail: kept; the flag only nulls the copy shown beside the toast. In 8 runs the save list held
   the report's quick save with a 320x180 `preview.png` (137 KB), byte-identical to the report's copy.
2. Wall beside CPU: above; none of the 10 is over 18 ms by the clock. One traced frame is (x-boss +33:
   20.29 ms, CPU 5.94: the box's quota stall, 11.79). The report's one blocking call is the quick
   save's marks file copy on the main thread: 1.9-7.9 ms a report, mostly CPU, up to 6 ms of flush
   wait. The screenshot read-back is CPU work.

**Choices.** CPU time, not a higher limit; step 3 not needed. The marks copy's wait is not gated (the
old gate counted it; a slow disk would hide it, `the longest by the clock` would show it). Follow-up
(about 20 lines): a span around `SaveCopyTo` adding its off-CPU time to the gated frame.

**For the lead.** The player's F6 quick save keeps its toast frame (10-14 ms x-boss, 16-21 x-left).
Other gates failed 7 of 20 runs (`open_cold` 6, `open_warm` 1), which `menu_open_verdict` retries.
Logs: `.scratch/bugreport-gate-flake/runs/`.
