# Review and fix B388 sphere-grid-mouse (agy Gemini 4 Neon, high)

You own the independent review of lane B388 in `/data/projects/ffx-unity-wt/sphere-grid-mouse` (branch
`lane/sphere-grid-mouse`). The implementer reported `ready c2308e25d` (head 18b2dd249); its report is
`.scratch/sphere-grid-mouse/REPORT.md`; the brief is `docs/lanes/briefs/B388-sphere-grid-mouse.md`. The diff is
`git diff ffxu-dev...HEAD` (11 files, +1974/−55: `SphereGridView`, `SphereGridPlanner`, `SphereGridDriver`,
`SphereGridBoard`, `SphereGridStock`, `UserSettings`, the USS, the self-test, tests).

The lane's changes: (1) Lock nodes get an `Activate (Lv. N Key)` button when adjacent with the key held, greyed with a
reason otherwise; (2) a collapsed "Fill Empty Node" section on empty nodes listing held fill spheres; (3) a toolbar
`Command` button (mouse-only path to the game's COMMAND panel) and wheel steps one row; (4) sweep previews grouped by
stat with sums, short spheres in red, and a "Stop before a skipped node" setting (`SphereGridStopBeforeSkip`).

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Game truth.** Every action goes through the game's own inputs (`SphereGridDriver`), never a direct write: check
   lock activation (key sphere kind by lock level, adjacency), empty-node fills (the exact fill sphere set, what the
   game allows on an empty node), and that a refused or cancelled action leaves the game's grid state unchanged.
   Compare with ffx-rust (read-only, `upstream/`).
3. **Sweep halt.** With "Stop before a skipped node" on, the sweep stops on the node before the first skip; off, it
   behaves as before. Check short-sphere counts against stock, the grouped sums against the per-node gains, and the
   setting's save/load and CLI override.
4. **Mouse and keys.** The Command button and wheel: no double inputs (wheel rapid scroll, click + key on the same
   frame), the panel's own keys still work, pad unaffected, focus and hover in both looks, 16:9/21:9, UI scale 1-2.
5. **Cost.** Per-frame allocations and main-thread time with the grid open (inspector, fill section open, long sweep
   preview): the pooled UI must not allocate per frame.
6. **Pictures.** Look at the lane's shots and take your own of each new UI piece in both looks at 16:9 and 21:9; say
   what each shows.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid|UserSettings|GameSettings"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse-review`, developer saves only
  (`--selftest-sphere-grid=mouse`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/sphere-grid-mouse/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f`
for REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save; never
  load or copy an owner report's saves.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
