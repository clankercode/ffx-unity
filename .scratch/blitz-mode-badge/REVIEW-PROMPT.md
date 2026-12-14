# Review and fix B368 blitz-mode-badge (agy Gemini 4 Neon, high)

You own the independent review of lane B368 in `/data/projects/ffx-unity-wt/blitz-mode-badge` (branch
`lane/blitz-mode-badge`). The implementer (agy) reported `ready e65970301`; its report is
`.scratch/blitz-mode-badge/REPORT.md`; the brief is `docs/lanes/briefs/B368-blitz-mode-badge.md` (follow-up of B366:
the owner's odd diagonals were the game's Manual B camera-relative steering). The diff is `git diff ffxu-dev...HEAD`:
an Auto / Manual A / Manual B label on the radar, a Manual B camera-forward wedge on the rim from the live camera yaw,
`movement` and `camera_yaw` on `ffxu.blitz.state()` (API 7), and a 2° gate in the `--blitz-diagonals` probe.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. The wedge's angle: the lane uses the live camera yaw, not the game's latched steering yaw, and says the latched one
   can lag while one direction is held during an orbit. Check whether the latched yaw is readable cheaply (read-only)
   and would be more honest; if so, say the cost; don't change the native ABI unless it is small and safe. In any case
   the wedge must never point the wrong way in the common case (a fresh press). Check the axis/mirroring against
   `BlitzRadar.PoolBounds.Map` with both attack directions.
3. The look: open the 12 pictures in `.scratch/blitz-mode-badge/shots-720/` and `shots-1440/` yourself. The label is
   small and dim at 1280×720: is it readable? Fix size/contrast if not, both looks. The wedge must not hide dots.
4. Cost: no per-frame allocation or string work (label cached per mode), the wedge drawn only in Manual B, nothing in
   Auto/Manual A; tutorial hides both.
5. Lua: the new fields are read-only, documented, and `nil` when not in a match; no API version bump needed? Say why.
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|Modding"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-mode-badge-review`, developer saves only: `--blitz-diagonals`
  and the mode shots, both looks; look at the pictures.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-mode-badge-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/blitz-mode-badge/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line
2 `reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and an owner-check line. Commit it last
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
