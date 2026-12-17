# B492 message-mark-nits: B461's next-page mark and frame-ring follow-ups

BACKLOG "B461 ui-polish-5", follow-ups 3, 7 and 9 (code only):

1. The next-page mark's fade takes its phase from the clock, not its own: a mark that appears mid-cycle starts
   half faded. Give it its own phase from when it shows (fade in from 0). Its per-window texture is not released on
   teardown: release it.
2. The results panel's per-frame ring costs four stores a tick while results are open: measure it (BenchProbe or
   the alloc/cost counters) and report the number; make it 0 work when the self-test isn't reading it.
3. Process fix: a lane's EditMode filter left out its own new test file. Add a check to `tools/` (or to
   `.scratch/land-batch.sh`'s companion test script in `tools/` if one exists) that lists test classes added on the
   branch (`git diff ffxu-dev... -- '*Tests.cs'`) and fails if a given filter selects none of them. Keep it a small
   script with its own test.

Tests that fail first for 1 (phase starts at 0 on show; texture released on teardown).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MessagePages|MessageView|BattleEnd|Results|QuitCodes|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- The new filter check run on this branch's own filter (passes) and on a filter that misses (fails).
