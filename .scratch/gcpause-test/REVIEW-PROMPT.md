# Review and fix B327 gcpause-test (glm-5.4, medium)

You own the independent review of lane B327 `gcpause-test`, in the worktree `/data/projects/ffx-unity-wt/gcpause-test`
(branch `lane/gcpause-test`). The implementer reported `ready 255066703`; its report is
`.scratch/gcpause-test/REPORT.md` and the brief is `docs/lanes/briefs/B327-gcpause-test.md`. The diff is
`git diff ffxu-dev...255066703` (2 files: `Runtime/Debug/GcPauseWatch.cs` and
`Tests/EditMode/GcPauseWatchTests.cs`).

Why it exists: `GcPauseWatchTests.TheWatchSeesACollectionItRunsThrough` failed in progress builds 141, 164, 169 and
173 under load, because the watch's low-priority spinner thread was starved. The lane moved the spinner's decision into
a pure `Step(stallTicks, collectionCountNow, ref State)`, tested it with made-up numbers, and kept one real-thread smoke
test in `[Category("Timing")]` that skips (Assert.Ignore) instead of failing when the spinner sees nothing.

You must not read image files. This is a small, test-only lane: keep the review short.

## Do

1. **The player is unchanged.** Compare the old and new `GcPauseWatch` loop line by line: the same floor, the same
   rules, the collection count still read only after a long stall, the same publish order, no new allocation or
   per-frame work. Say plainly whether any behaviour in the player changed.
2. **The tests prove the rules.** Each `Step` test must fail on a broken `Step` (the report says it tried 9). Check
   at least two of those mutations yourself. Check the smoke test can't hide a real bug: what does it still assert
   when it doesn't skip?
3. **No new flake.** Run `tools/unity.sh test EditMode "GcPauseWatch|AllocCounter|BenchProbe"` at least 5 times,
   with the machine as it is (don't start load loops of your own). Note any skip or failure.
4. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "GcPauseWatch|AllocCounter|BenchProbe"`.
- No player run or sweep is needed (test and debug-watch code only), unless step 1 finds a player change.

## Finish

Write `.scratch/gcpause-test/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, the player-unchanged answer, the runs, and follow-ups.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both
  sides).
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`, not even read-only. Stop only PIDs you started and recorded
    (`$!`); wait on exact PIDs.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A release build (`tools/release.sh`) may hold the build lock for a while: queue behind it, never break it.
