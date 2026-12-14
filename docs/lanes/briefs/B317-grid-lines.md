# B317 grid-lines: sphere grid lines, true curves, path gaps and who unlocked a node

Owner bug report (in-game report tool, build 168, Remastered, the sphere grid menu at Mt. Gagazet). Read-only copy:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-b/reports/2026-12-14_0951_mtgz00/` (`screenshot.png` and
`map.png` show it).

> "the red lines and some of the links are hard to see. Also the curves, can we draw those as proper curves not like
> 32 segment circles/arcs please. And the path players have traveled, there are small gaps on the outer side of curves
> in the glowing segments. Also, when hovering a node, please show which characters have unlocked it."

The FFXU sphere grid is our own view (`Runtime/UI/SphereGridView.cs`, `Runtime/UI/SphereGrid/`), built by B32
sphere-grid, then B254 sphere-load, B259 grid-tidy and B275 sphere-playback.

## Do

1. **Readable lines.** The red lines and some links are hard to see against the background. Raise their contrast
   (colour, width, an outline or glow) so every link reads clearly at the default zoom and zoomed out, in both looks
   if the grid has two. Keep the game's colour meaning (which link colour means what).
2. **True curves.** Arcs are drawn as ~32-segment polylines and look faceted. Draw curves smooth at any zoom: e.g.
   an analytic arc in the shader (signed distance to the arc), or segments picked from the arc's on-screen length so
   no edge is ever visible. No cost blow-up: say the draw cost before and after.
3. **No gaps in the travelled path.** The glowing travelled-path segments show small gaps on the outer side of
   curves: thick strokes built from separate quads leave wedges at the joins. Join them (miter/round joins, or one
   continuous strip, or the same analytic arc as 2) so there is no gap at any zoom or curvature. Fix it for every
   stroke the grid draws, not only the path.
4. **Who unlocked a node.** When the pointer hovers a node (and when the cursor sits on one with keys or pad), show
   which characters have activated it: their small portraits or names, read from the game's own sphere grid data.
   Keep the existing hover card; add to it.

Earlier lanes to read: B32 sphere-grid, B254 sphere-load, B259 grid-tidy, B275 sphere-playback. Briefs in
`docs/lanes/briefs/`; evidence in `/data/projects/ffx-unity/.scratch/landed/<lane>/`.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid"`. Tests: the arc tessellation/curve rule (no
  chord error over a small pixel bound at any zoom), the joins (no gap between consecutive segments of a path), and
  the unlocked-by lookup from a built grid state. Each fails without its change; one mutation you run yourself.
- Live on x-left (the sphere grid self-test, `Runtime/SelfTests/SphereGridSelfTest.cs`, or the menu on a developer
  save): before/after pictures at default zoom, zoomed in on a curve, and zoomed out; a hover card showing who
  unlocked a node. Look at them yourself.
- Cost: the grid view's main-thread work and GPU, mean + p95, open and panning, before vs after.

## Report

`.scratch/grid-lines/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; per item the change, before/after picture
paths, tests and mutation, cost, follow-ups, and an owner-check line ("try in build NNN: …"). Commit it with
`git add -f`, last, and stop. Don't start your own independent review: the lead starts it.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "Lua first" where the UI fits it) and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/grid-lines`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **The owner's report** is read-only: read `report.md`, `screenshot.png`, `map.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy the owner's saves; use developer saves.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/grid-lines`. Developer
  saves only; never `~/.config/unity3d/`. `--exclusive` at most 300 s, windowed. Never touch windows on this
  machine's desktop. Build the player from your head (`xleft.sh sync`). Clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git; pictures stay in `.scratch/grid-lines/`. The game folder,
  `upstream/`, ffx-rust and Steam are read-only. No GPL/LGPL.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait. A progress build may hold the
  build lock: queue behind it, never break it.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
