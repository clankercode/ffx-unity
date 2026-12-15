# Review and fix B367 alloc-flake (glm-5.4, medium)

You own the independent review of lane B367 in `/data/projects/ffx-unity-wt/alloc-flake` (branch
`lane/alloc-flake`). The implementer reported `ready 110b8ce29`; its report is `.scratch/alloc-flake/REPORT.md`
(evidence beside it); the brief is `docs/lanes/briefs/B367-alloc-flake.md`. The diff is `git diff ffxu-dev...HEAD`:
tests only, 20 files under `Tests/EditMode`, a new `Allocations.LeastBytes` helper that counts a window's bytes only
when the per-thread sampler says this thread allocated, least of 3 windows.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. The claim: the 1440 B is Mono's finalizer thread at the start of a collection, not `MessageView`. Read the
   evidence and judge if it proves this. Say plainly if it does not.
3. The helper must not hide a real allocation on the test's own thread: write (or find) a test that allocates on the
   test thread inside a window and check `LeastBytes` still fails it, in every converted test's style. A helper that
   can never fail is a blocker.
4. Least of 3 can hide an allocation that happens once in 3 windows (a lazy path every third frame, say). Check the
   converted tests: does any of them now pass something the old single window caught for a real reason? Planted
   checks must still fail.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MessageView|Blitz|Subtitle|Alloc"` twice.
- No player runs (no product code).

## Finish

Write `.scratch/alloc-flake/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then send the lead a short summary and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
