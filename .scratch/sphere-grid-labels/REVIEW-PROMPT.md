# Review and fix B348 sphere-grid-labels (agy Gemini 4 Neon, high)

You own the independent review of lane B348 in `/data/projects/ffx-unity-wt/sphere-grid-labels` (branch
`lane/sphere-grid-labels`). The implementer reported `ready 92e8fc66e`; its report is
`.scratch/sphere-grid-labels/REPORT.md`; the brief is `docs/lanes/briefs/B348-sphere-grid-labels.md` (owner reports
2214/2218/2227: no wrapping in Sphere Grid boxes, boxes grow right, drop the passive floating node box). The diff is
`git diff ffxu-dev...92e8fc66e` (`UI/SphereGridView.cs`, `ffxu-sphere-grid.uss`, `SphereGridSelfTest.cs`, tests).

## Do

1. The floating box: only the passive cursor card is gone; hover cards still show on every node, with the mouse
   and when the pad/keys move the cursor if that is how hover worked before. Say plainly which input paths show a
   card now.
2. No wrapping: `white-space: nowrap` must not let any box run off screen. Boxes grow right up to the screen edge,
   then wrap only between whole names. Check 1280x720, 1920x1080, 2625x1347 at panel 0.80, 21:9, and JP text.
3. Removing `flex-wrap` and the fixed widths: no layout cost per frame (no rebuilds while hovering), nothing else
   in the Sphere Grid UI (top bar, inspector, buttons, sweep stop) clips or overlaps.
4. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid|TriangleHeader"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-labels-review`: the implementer's
  `--selftest-sphere-grid=labels` run (devsave 109) in both looks at two sizes. Look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-labels-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/sphere-grid-labels/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and pictures, follow-ups and the owner-check
line. Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the box after (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
