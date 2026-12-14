# B327 gcpause-test: make the GcPauseWatch tests independent of thread scheduling

`GcPauseWatchTests.TheWatchSeesACollectionItRunsThrough` failed full EditMode again in release 173 (2026-12-14 13:40,
load 12-14): "GC.Collect suspends the spinner, expected >= 1, was 0". It also failed in releases 141, 164 and 169;
three fixes each lengthened or moved a wait (1b6a67091, 296255821, b14cb180e). It passes alone.

## Why waits don't fix it

`Runtime/Debug/GcPauseWatch.cs` runs a spinner thread at `ThreadPriority.Lowest`. It counts a pause only when its own
loop measures a stall of at least 0.2 ms **and** `GC.CollectionCount(0)` changed since its last look. Under a full
release's load the lowest-priority thread can go unscheduled for the whole 2 s the test waits, so it never looks.
Any timed wait only makes this rarer.

## Do

1. Split the spinner's decision from the thread: a pure step, e.g. `internal static Step(long stallTicks,
   int collectionCountNow, ref State s)`, that applies the existing rules (min stall, count changed → pause; count
   unchanged → other stall; longest/total kept). `Loop()` calls it; behaviour in the player is unchanged.
2. Rewrite the tests to drive `Step` directly with made-up stalls and counts: a collection is seen; a stall with no
   new collection is an "other stall"; a short stall is ignored and the count change is still seen on the next long
   stall; longest ≤ total; Start/Stop/Restart reset the counters. No `Thread.Sleep`, no wait on the real spinner.
3. Keep at most **one** smoke test that uses the real thread. Mark it `[Category("Timing")]` and make it tolerate
   starvation: skip with `Assert.Ignore` and a reason if the spinner never got scheduled. Say in the report whether
   release.sh excludes that category (it should not fail a release).
4. Each new test fails against a deliberately broken `Step` (show it in the report).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "GcPauseWatch|AllocCounter|BenchProbe"`.
- Run the GcPauseWatch tests 20 times in a row (one `tools/unity.sh test` call per run is fine), with a CPU load in
  the background you start and stop yourself (e.g. `stress-ng --cpu 0 --timeout 600s` if installed, or N busy
  `sh -c 'while :; do :; done'` loops you record by PID and kill). Report 20/20.
- No player run needed: no player code path changes behaviour.

## Report

Write `.scratch/gcpause-test/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- what changed, the tests and how each fails against a broken `Step`;
- the 20-run result under load;
- follow-ups.

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/gcpause-test`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **You must not read image files.**
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
