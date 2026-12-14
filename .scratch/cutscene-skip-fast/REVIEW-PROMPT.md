# Second review and fix B344 cutscene-skip-fast (agy Gemini 4 Neon, high)

You own the closing review of lane B344 in `/data/projects/ffx-unity-wt/cutscene-skip-fast` (branch
`lane/cutscene-skip-fast`). The implementer reported `ready 70f955fa0`; its report is
`.scratch/cutscene-skip-fast/REPORT.md`; the brief is `docs/lanes/briefs/B344-cutscene-skip-fast.md` (owner reports
1010 + 1542: cutscene skip too slow; add a Skip cutscene button). An in-lane Opus review of 08ec9b970
(`.scratch/cutscene-skip-fast/REVIEW.md`, untracked) said land with follow-ups; its findings 1-3 were fixed in
70f955fa0 and were never re-reviewed. The diff is `git diff ffxu-dev...70f955fa0` (new native
`cutscene_skip.rs` confirm pacer, x16 skip, Skip cutscene button, setting and flag).

## Do

1. Merge `ffxu-dev` into the lane first (it is behind) and commit the merge.
2. Re-review 70f955fa0's fixes: the pacer's own refusals (title/boot, Blitzball match maps, movie, FFXU UI), the
   on-flag cleared when a game stops, per-skip press counts. Then the pacer itself: it must never press Confirm at
   a choice, number entry, name entry, save screen, shop, battle or anything the player must decide.
3. Open findings from the first review, fix them:
   - 4: run a live skip on a scene with many dialogue lines (a developer save that reaches one) and report the
     before/after time and how many presses the pacer made. The report shows 0 presses in the 3 measured scenes,
     so prove the pacer actually advances text.
   - 5: speed-restore tests for every way a skip ends (finish, cancel key, click, choice reached, battle starts,
     room change, game stop, Esc menu, focus loss).
   - 6: the two hard-coded game addresses: rebase them like the rest of the native code.
   - 7: a click and Ctrl+Shift+Right in the same frame must not cancel each other.
4. Lane B351 (Sg_CanSpeedUp refusal above ×1) is in review elsewhere; don't copy its fix here. Note in REVIEW.md
   that bvyt10 (devsave 72) is expected to pass only once B351 lands.
5. Each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Skip|Cutscene|Movie"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cutscene-skip-review`, developer saves only: the many-lines
  scene, a choice scene (must stop at the choice), and the button (shown after 4 s, one click).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cutscene-skip-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/cutscene-skip-fast/REVIEW2.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit
it last (`git add -f` for REVIEW2.md only), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the box after (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
