You review lane B557 wallclock-tests in /data/projects/ffx-unity-wt/wallclock-tests (branch lane/wallclock-tests,
head bc08789b0: code 6689d4375 + the REPORT). Work only in this worktree. Effort: medium. Tests and RULES only.

Read docs/lanes/RULES.md, the brief docs/lanes/briefs/B557-wallclock-tests.md and
.scratch/wallclock-tests/REPORT.md. Then review `git diff ffxu-dev...HEAD`. Fix what you find (commit each fix), and
review it for:

1. Flake risk. The new limits sit at 1.6-2.5x the idle ratio. The brief asked for about 3x, and ClothFallbackTests
   uses 3x. Run each of the four tests 10 times on this box (idle and under your own load, e.g. a `stress-ng` or busy
   loop you start and kill by PID). Record min/median/max of the ratio. A limit that fails even once in those runs is
   a flake: widen it, but keep it under the planted-3x figure the REPORT measured (33.8, 4.5, 2.9, 0.0026). If
   widening it puts the limit over the planted 3x figure, say so and choose the better test instead. The point of the
   lane was to stop release flakes, so a tight limit that fails under load is worse than the old one.
2. Does each test still guard what it did? Check these against the old test:
   - The B523 worst-turn and review-turn tests must still keep their step-count asserts (`BudgetSteps <
     ModBudget.FreeSteps`) untouched.
   - `B523PostlandWorstProfileResumesAreMeasured` must be unchanged.
   - `Least(prepare, work)`: is prepare really outside the timed part? Does a fresh host per block change what is
     measured (cold caches, JIT)? Check that it can't hide a real slowdown.
3. The census: grep for any wall-clock assert left behind (Stopwatch, Elapsed, realtimeSinceStartup, DateTime, `*Ms <`
   against a fixed limit) in Tests/EditMode. Check each one the REPORT left on the wall clock really guards against
   "does not hang" and not speed.
4. The RULES.md bullet: short, clear, and pointing at LoadFreeTiming.

Checks: `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`; `tools/unity.sh
test EditMode "SmartAutobattle2|FloraWrongPlaces|HudAnimAvoidance|LoadFreeTiming"` plus any class you touch. Report
total/passed/failed/skipped from the result XML. No player runs, no pictures.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree (/data/projects/ffx-unity).
- Never use pgrep -f, pkill -f or killall; kill only PIDs you started.
- Before each commit:
  1. restore any re-saved Settings/*.asset and ProjectSettings/*.asset;
  2. run `git checkout -- unity/FFXUnity/Packages/`;
  3. git add;
  4. run `python3 -I tools/check-privacy.py`;
  5. commit with no attribution lines.
- Merge ffxu-dev if it moves.

Finish by writing .scratch/wallclock-tests/REVIEW.md:
- line 1: `land`, `land with follow-ups` or `do not land`;
- line 2: `reviewed head <sha>`;
- then findings, fixes with commits, the ratio table from point 1, checks with numbers, follow-ups, and "owner check:
  none".
Commit it last with `git add -f`. The working tree must be clean afterwards. Send the first line of REVIEW.md, the
head sha and the filter you ran to "ffx-unity" with SendMessage, then stop.
