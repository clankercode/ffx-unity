review bugreport-frame: land with follow-ups
a4e28293

## Findings and fixes (high first)

1. **High: the hold could hide real work.** Fixed in a4e28293. `BugReports.cs` BoxHold read `cpu.pressure` "some", which counts every task that waits for a processor, the game's own job workers included. Reproduced: 4 workers × 8 ms on 2 CPUs, no quota. A 16 ms frame came out as 1.3-2.4 ms. "full" (all of the group stalled) kept the 16 ms. Under a real quota "some" and "full" are equal (248/248, 381/381 ms), so nothing is lost. `cpu.stat` throttled_usec is summed over CPUs and isn't a per-frame figure.
   The same commit:
   - reads nothing (no file, zero hold) unless the group or a parent has a `cpu.max` quota;
   - stops counting the reading's own time twice (`OutsideMs`);
   - gives an unbounded frame no hold, where before it took the next span's;
   - updates the doc; adds 4 tests.
2. **Medium: KeptPng leaks.** Fixed in 04a5f37a. A dark screenshot that was retaken, and a shot with no report folder, were never disposed.
3. **OK, no change:**
   - LogTail, checked against 089's report: same 8 files, same 1478-line tail, the same "... 11 more times" dedupe at the same line. PNG sizes differ by 0.1% and the snapshot only in frame counters.
   - Kept thumbnails: 2 × 225 KB.
   - A reopened saves view rebuilds its list.
   - `WarmWaits` is Mono-only (`#if !ENABLE_IL2CPP`).
   - ReportTrace is off without its flag. No dead code to trim.

## Checks
- `unity.sh check`: ok. Filtered EditMode: 47/47. Full EditMode: 2029 total, 2019 passed, 0 failed, 10 skipped. Sweep 7 15 27: 3/3 exact.
- menu-open bug_report, raw / hold / adjusted (ms):
  - x-boss beside walk: 24.3/0/**24.3 FAIL**; 20.2/17.4/5.8; 24.3/15.6/8.7.
  - x-boss traced: 21.5/18.5/5.9; 23.3/12.2/11.1; 6.9/0/6.9.
  - x-left `--exclusive`: 12.1, 12.3, 14.3 (hold 0).
- Every traced heavy frame was a real hold, e.g. +24: CPU 2.37 ms, "full" stall 18.71 ms.
- open_cold menu_ms: 1.6-4.7 in 9 runs (089: 2.2). k02's 6.15 is noise; the lane doesn't touch the open path.
- With its one retry, the release passes: 1 fail in 6 x-boss runs.

## Follow-ups
- The untraced x-boss run 1 had a 24.3 ms frame with no "full" stall. Was it real work or a hold "full" missed? Trace more x-boss runs.
- x-left's longest frame is 12-14 ms (the save toast's frame).
