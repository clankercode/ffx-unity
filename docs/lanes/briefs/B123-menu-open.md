# Lane B123 `menu-open`: the Esc menu and every FFXU panel open without a stutter

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance": one slow panel is a general problem.
- `docs/lanes/BACKLOG.md`, the entry "The PC (Esc) menu's open is a visible stutter again".
- The bench: `Runtime/SelfTests/PcMenuBench.cs` (`--selftest-pc-menu-bench --devsave=7`; `OpenGateMs` = 1 ms on the
  menu's own share of the open, after the pause edge), `PcMenuMeasurements`, and B7's review that had it passing
  (`.scratch/landed/b7-pc-menu/review/`, commit 2934d08f).
- The menu: `Runtime/UI/PauseView.cs`, `PcMenuCore.cs`, `PcMenuBackdrop.cs`, `ffxu-pc-menu.uss`, and B111
  `pause-info` (the left rail's map still, landed just before this lane; `.scratch/landed/pause-info/REPORT.md`).

Write in English. One commit per step (or more).

## The problem

On ffxu-dev the bench fails its own gate: a cold open's frame is 18-21 ms (the menu's own share 12.6-16.3 ms), warm
opens 5.3-8.0 ms (own share 1.0-4.0 ms); B7's review had both under 1 ms. B111 measured where the cold open goes on
build 073: `UIElementsRepaintPanels` 11.2 ms and `LateUpdate` 3.8 ms in the open frame (trace in
`.scratch/landed/pause-info/baseline-073.log`), and the rail's map still costs 4.9-7.1 ms the first time it is drawn
at a size (the bench opens before the room's map is in, so its cold open pays that too). One run showed a 4.0 ms
pause edge; that is the game's pause call.

## What to do

1. **Find what grew.** Bisect with the bench on x-left (`--exclusive`, short runs) between 2934d08f and ffxu-dev, or
   profile one cold and one warm open (Unity's profiler markers, or the `PcMenuMeasurements` phases), and name each
   piece of the open frame: style resolution and layout of the panel tree, text mesh generation, first-use font atlas
   growth, image uploads (the map still, the backdrop/blur capture), Lua windows, page builders (Saves, Settings),
   `LateUpdate` work that runs on the open.
2. **Fix the cause for every FFXU panel that opens the same way** (the Esc menu and its pages, the F12/F9 dev
   panels, the saves menu, the shop, the battle menus, the room graph): warm the tree, styles and font atlas during
   boot or room load (off the open frame, never in a visible frame of its own); keep pages built and toggle
   `display` instead of rebuilding; upload images ahead or on the next frame; spread anything left over frames
   without a visible change. The first open after boot and after a UI-scale or resolution change must also pass.
3. **Keep it from drifting.** Add the bench (or a short version, under 60 s) to `tools/release.sh`'s checks so a
   build reports a menu-open regression, and say what it costs the release.

## Checks

- EditMode tests for any rule you add (what is warmed, when); `tools/unity.sh check`;
  `tools/unity.sh test EditMode 'PcMenuTests|PauseInfoTests|GameUiTests|<yours>'`.
- The bench on x-left `--exclusive` (cold and warm, five runs each) and on x-boss hidden: the gate passes, with the
  open frame's main-thread work, render thread and GPU (mean, p95, p99) against ffxu-dev. Boot and room-load time
  before and after (warming must not move the stutter to a visible frame).
- `tools/xleft.sh sweep 7 15 27` stays exact.

## When done

Write `.scratch/menu-open/REPORT.md` in the worktree, first line `ready <sha>`: what made the open slow (each piece
with its ms), the fix and which panels it covers, the bench before/after on both boxes, the release check and the
test totals. Commit it with `git add -f` as the last commit, and stop.
