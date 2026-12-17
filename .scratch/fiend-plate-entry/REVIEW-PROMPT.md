You are the independent reviewer (and fixer) for lane B533 fiend-plate-entry in
/data/projects/ffx-unity-wt/fiend-plate-entry (branch lane/fiend-plate-entry, ready 024a825dc, report 4750716e3).
Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B533-fiend-plate-entry.md, and
.scratch/fiend-plate-entry/REPORT.md. Diff: `git diff ffxu-dev...HEAD` (ModHudAnim OverheadAnchorSmoother.StepWorld,
ModBadges HudFollowLayout.Place, FiendPlateEntrySelfTest, FiendPlateEntryTests, docs/dev-tools.md). The lead has
already looked at the after2 stills (plates sit just above each fiend on first draw, none pinned at the top inset):
do not redo pictures unless you change placement.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. The divergence snap: a settled head more than 2 heights from the held offset restarts on the raw head. Is the
   threshold right for every follow group (fiends, party, multi-part bosses, flying fiends that bob, a target that
   dies or shatters)? Can it fire every frame (oscillating snap) on a fiend whose head bone swings in an attack?
2. The Place filter: non-finite, behind-camera and off-layer heads draw nothing until a valid point; the first valid
   point snaps with no travel. Is the filter before the sort side-effect free (does a rejected item keep stale
   state, leak a pooled element, or shift other plates' order)? Does a plate that leaves the screen and comes back
   snap again rather than travel from its old spot? Any other HUD users of HudFollowLayout that now lose a label
   they should keep (e.g. a label that is meant to clamp to the edge)?
3. Cost: nothing new per frame beyond a few compares; no allocations.
4. Tests: do the 5 FiendPlateEntryTests fail on the old code and pin the rules (snap, filter, off-screen entry)?
5. The residual the lane noted (40,0,1: the Flan plate follows the raw head's emergence swing through the shatter
   for ~4 frames): acceptable, or a one-line fix?
6. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` with
   `FiendPlateEntry|ModHudFloatWord|OverheadBadge|QuitCodes|FloatSortGuard|StaticTablesGuard` (widen it if it misses
   a changed test class), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/fiend-plate-entry/filter.txt. After any code fix: one hidden x-boss run of the lane's self-test on
   devsave 58 (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fiend-plate-entry, developer saves only) as the lane ran it
   (see REPORT). PID 2496191 / 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean the boxes at the end.

Finish with .scratch/fiend-plate-entry/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-ember-1.1 trial)" section
  (what the lane did well and badly), follow-ups, and an owner-check paragraph (what the owner should try in the
  build).
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha and
the filter you ran. Then stop.
