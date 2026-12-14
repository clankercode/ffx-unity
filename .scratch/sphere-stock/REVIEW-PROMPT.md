# Review and fix B358 sphere-stock (agy Gemini 4 Neon, high)

You own the independent review of lane B358 in `/data/projects/ffx-unity-wt/sphere-stock` (branch
`lane/sphere-stock`). The implementer reported `ready ae098eaa1`; its report is `.scratch/sphere-stock/REPORT.md`;
the brief is `docs/lanes/briefs/B358-sphere-stock.md` (owner request: show the count of every held sphere, not only
the 5 basic ones, in the Sphere Grid top bar). The diff is `git diff ffxu-dev...ae098eaa1` (11 files, about 1500
lines: `Runtime/UI/SphereGrid/SphereGridStock.cs`, `SphereGridView.cs`, `ffxu-sphere-grid.uss`, tests).

Claimed design: spheres are found from native `FXSB` (`SphereGridBoard.Spheres`, item.bin + sphere.bin) and grouped
by `sphere.bin` Behaviour/Range/Special, never a hard-coded item list; zero-count kinds hidden; short tags derived at
run time from the game's own text; hover tooltip with full name and count; 0 B/frame steady state.

## Do

1. Check the grouping against the game data for every sphere kind (all 30 in sphere.bin): does each land in the
   right group, does any held sphere go missing, could a non-sphere item appear? Are the short tags right in every
   language the game ships (EN/JP/FR/DE/IT/ES/KR/CH), not just EN/JP/FR?
2. Layout: no overlap with the header, party pills, stats, Use Sphere panel, Inspector, dock or the bottom toolbar
   (the footer now reserves the toolbar's measured width, `ToolbarReserve()`, e95be7280) at 1280x720, 1920x1080,
   2560x1080 and 1024x768, Interface scale 100% and the largest, both looks. A save holding many kinds at once.
3. Steady-state cost and allocations while the grid is open and while hovering/panning; the redraw key must not
   rebuild the row every frame.
4. Counts update live when a sphere is used or gained, and the tooltip never shows a stale item after a pooled chip
   changes.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid|TriangleHeader"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-stock-review`, developer saves only:
  `--selftest-sphere-grid=stock` at the sizes above; look at every picture you take.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-stock-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/sphere-stock/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git (the owner screenshot `owner-red-boxes.png` stays untracked); clean the box after
  (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
