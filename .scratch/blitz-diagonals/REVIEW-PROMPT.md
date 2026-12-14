# Review and fix B366 blitz-diagonals (agy Gemini 4 Neon, high)

You own the independent review of lane B366 in `/data/projects/ffx-unity-wt/blitz-diagonals` (branch
`lane/blitz-diagonals`). The implementer (agy) reported `ready 215b52eb2`; its report is
`.scratch/blitz-diagonals/REPORT.md`; the brief is `docs/lanes/briefs/B366-blitz-diagonals.md` (owner: keyboard
diagonals in blitzball don't move at 45° on the radar). The diff is `git diff ffxu-dev...HEAD`: no product change, two
read-only test accessors in `GameInput.cs`, a `--blitz-diagonals` live self-test, 5 EditMode tests, a dev-tools recipe.

The lane's finding: cause (a), the game's own "Manual B" control mode steers relative to the camera
(`PlayerSetDirFix(0, 0)`, camera yaw latched until the stick turns > 0.349 rad); "Manual A" steers relative to the pool
and gives exact 45° diagonals; FFXU's input mapping (b) and radar frame (c) are right.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. Check the finding independently, read-only: the Manual A/B setting (`v215`), `PlayerSetDirFix`, the camera-yaw
   latch, in the shipped blitz scripts (`bltz0000`, `bltz0002`, any other match scripts) and the references
   (`upstream/ffx-rust`, ff33 notes, `/data/projects/ffx-*`). Is Manual B the default the owner most likely had? If
   the finding is wrong, that is a blocker.
3. Check (b) and (c) yourself: what a keyboard diagonal sends through `GameInput` (both axes, full or normalised), the
   pad stick, and the radar arrow's frame versus the pool's axes in both control modes. The live log must show
   numbers for both modes; rerun the probe once yourself (developer saves only).
4. The test accessors: read-only, test-only, no cost in a player (no per-frame work or allocation).
5. The owner's question: write two or three plain sentences the lead can pass on (what Manual A/B do and how to
   switch). If an FFXU change would clearly help (for example a radar arrow or hint that shows camera-relative
   steering in Manual B), say so as a follow-up with its cost; don't build it.
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|GameInput|Pad"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-diagonals-review`, developer saves only: `--blitz-diagonals`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-diagonals-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/blitz-diagonals/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line
2 `reviewed head <sha>`, then findings, fixes with commits, checks, the owner sentences, follow-ups. Commit it last
(`git add -f` for REVIEW.md only, then commit it), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working; don't end your turn while they run.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git (no pictures, no game text); clean the boxes after (`--host x-left clean --all`,
  `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
