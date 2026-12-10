# B228 test-gaps: two tests the reviews asked for

Small lane (Sonnet medium). Two follow-ups, tests only unless a test finds a real bug.

1. **FireRuntime's merge loop** (from B224 `guad-candles`, landed dc8b3aeb). `Runtime/Look/Fire/FireRuntime.cs`
   ~760-800 merges stacked halves (`FireCatalogue.StacksWith`) and keeps one fire per entry for candles
   (`FireRule.OneFirePerEntry`). Only the census (`FireCensusSelfTest.cs`) drives that logic today. Add EditMode
   tests that drive the runtime's own loop: three candle wicks 2.4 u apart stay three fires; two mirrored halves
   of a fireplace within 3 u become one; a torch next to a candle doesn't merge with it. If the loop needs a
   seam to be testable, add the smallest one.
2. **The battle A/B can't see planted faults** (from B222 `battle-ab-load`, landed e9d6344c).
   `native/ffx-unity-core/tests/fast_paths_battle_ab.rs` compares recorded battle events, which never read the
   bytes some fast paths write: planted faults (calc_element +50, skeleton bounds zeroed, calc_element skipped)
   still pass. Record a CRC of the bone matrices and bounds per update (or of whatever those fast paths write) in
   both runs and compare them, then prove each planted fault now fails (test-only flags). If that is too slow for
   `native.sh test`, say in the test's header that the B205 census owns byte-equality, and show the census
   catches the three faults instead.

## Start from

`tools/wt.sh new test-gaps`. Read `.scratch/landed/guad-candles/` and `.scratch/landed/battle-ab-load/` if present,
and the BACKLOG entries (search "merge loop" and "fast_paths_battle_ab").

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Fire|FireRuntime|FireCatalogue"`.
- `tools/native.sh clippy` and `tools/native.sh test` (it holds the shared-target lock itself).

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Never `pgrep -f` or `pkill -f`; stop only PIDs you recorded. One Unity job at a time; check `free -g` first.
- Nothing derived from the game goes into git. ffx-rust, `upstream/` and the game folder are read-only.
- Commits: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/` first; then git add, `python3 -I tools/check-privacy.py`, commit, no attribution.

## When done

Write `.scratch/test-gaps/REPORT.md` (line 1 `ready <sha>`; then the tests, what each catches, the planted-fault
results, the checks with numbers), commit it last with `git add -f`, send the lead a 3-line summary and stop.
