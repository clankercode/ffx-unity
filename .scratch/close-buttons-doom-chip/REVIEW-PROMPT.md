# Review and fix B387 close-buttons-doom-chip (glm-5.4, medium)

You own the independent review of lane B387 in `/data/projects/ffx-unity-wt/close-buttons-doom-chip` (branch
`lane/close-buttons-doom-chip`). The implementer reported `ready ebfb208c7`; its report is
`.scratch/close-buttons-doom-chip/REPORT.md`; the brief is `docs/lanes/briefs/B387-close-buttons-doom-chip.md`.
The diff is `git diff ffxu-dev...HEAD` (BattleStatuses.ChipText, SensorView, BattleMenuView status strip, BugReports,
two USS files, tests).

The lane's changes: (1) battle status chips read `Doom (N)` with the game's count (plain `Doom` if unknown), redrawn
when the count changes; (2) the Scan window has an X button at its top right that taps Confirm (closes it like the
game's own key); (3) the bug report box has Save and Cancel buttons doing what Ctrl+Enter and Esc do.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. Correctness: the Doom count source (B375's read) is the game's, the chip never shows a stale count after Doom ends
   or the battler dies/leaves, other counted statuses are not broken, no per-frame allocation (string table, cache
   key). The Scan X: one click closes exactly once (no double Confirm reaching the game when the window is already
   closing, no Confirm leaking to the battle menu underneath), no focus stolen, keyboard/pad unchanged. Bug report:
   Save/Cancel can't double-save, take no focus (B135), and Esc/Ctrl+Enter still work.
3. Look at the USS changes for both looks (Remastered and Classic) and 16:9/21:9 by reading the layout code and the
   layout test; no player runs are needed for this small lane.
4. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleStatus|BattleHud|Sensor|BugReport|Badge|BattleMenu"`.

## Finish

Write `.scratch/close-buttons-doom-chip/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or
`not ready`), line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last
(`git add -f` for REVIEW.md only), then stop. Your final answer is one line: `B387 review <verdict> <sha>`.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in this worktree. Never edit the main tree, never push, never run
  `tools/wt.sh land`. No subagents. You cannot read images; don't try.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any save.
- Long jobs: wait on their exact PID. Never `pgrep -f`, `pkill -f` or `killall`.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
