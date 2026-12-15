# Review and fix B378 tick-closures (glm-5.4, medium)

You own the independent review of lane B378 in `/data/projects/ffx-unity-wt/tick-closures` (branch
`lane/tick-closures`). The implementer reported `ready 8bc39bf07`; its report is `.scratch/tick-closures/REPORT.md`
(census in `census/`, logs in `logs/`); the brief is `docs/lanes/briefs/B378-tick-closures.md`. The diff is
`git diff ffxu-dev...HEAD` (10 runtime files: `AutosaveKeeper`, `SaveController`, `CameraModes`,
`ClickToMoveController`, `BattlePortraits`, `LoadingModel`, `LoadingView`, `CtbBar`, `MessageView`; 3 test files).

The lane's cause: C# makes a method's closure on entry whichever way the call goes, so eight per-frame methods with a
lambda capturing a parameter or local allocated 48-176 B every frame. Each lambda moved into a small method made only
when that work starts.

## Do

1. Merge `ffxu-dev` into the lane (it is behind), and commit the merge.
2. **Same behaviour.** For every changed method, read old and new side by side: the same result for every input, the
   same order, the same side effects, the same early returns. Two need care:
   - `MessageView.Separate` swapped a LINQ/lambda sort for an insertion sort: it must keep the old order exactly,
     including ties (the old sort's stability), and handle 0, 1 and many items.
   - `CtbBar.Get` (56 lines changed) and `SaveController.Tick` (66): no branch lost, no state now shared between calls
     that was per-call before (a cached delegate or field that captures a stale value).
3. **The tests prove it.** `PerFrameClosureTests` / `AutosaveKeeperTickTests` must fail on ffxu-dev's runtime files
   (revert them in a scratch commit, run, restore) and must not be flaky (allocation counts on the test runner: run
   the filter twice). Add a behaviour test where a changed method had none (at least `Separate`'s order with ties).
4. **The census.** Spot-check three rows of `census/CENSUS.md` marked "no closure" or "not steady" against the IL or
   source; say if any production per-frame method still allocates on its idle path.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "PerFrameClosure|AutosaveKeeper|LoadingScreen|Save|CtbBar|MessageView|ClickToMove|CameraModes|BattlePortraits|Ctb"`.
- No live runs needed unless you change product behaviour; then the sweep:
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/tick-closures-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/tick-closures/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean any run folders you made on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save.
- Long jobs run in the background; wait on their exact PID (`tail --pid=<pid> -f /dev/null`) inside your turn and keep
  working. Don't end your turn while a job runs.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents. You can't read
  images.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
