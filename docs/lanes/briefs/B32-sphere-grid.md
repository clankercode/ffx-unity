# Lane B32 `sphere-grid`: a working sphere grid screen, and the tutorial you can skip

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05: "skippable tutorials, like the sphere grid. you talk to rikku on al bhed ship and she takes
you through the sphere grid tutorial. The tutorial / sphere grid itself needs to implemented too (currently it just
shows the dialog msgs and which node is selected, but it doesn't animate, zoom in, show any menus, etc). We should
only worry about the simplest impl yet because we'll do a proper polish later."

So: **simplest working version first.** Plain, readable and correct beats pretty. A polish lane comes later.

## What exists

- The game runs the sphere grid itself (its PS2 screen, `eiAbmCalc`/`AbmapPadCtrl`): it reads the pad, moves the
  cursor, opens its panels and spends the spheres. FFXU only draws. The game's own picture of the screen isn't
  shown, so whatever the game draws there FFXU must draw.
- `Runtime/UI/SphereGridView.cs` (73 lines): today's whole view. A dimmed full screen, the nodes as dots and the links
  as lines, scaled so the **whole grid** fits the window, the cursor's node bigger, a title "Sphere Grid / <name> ▸
  <node kind>". No zoom, no camera that follows the cursor, no panels, no menus. `FieldMenuView.cs` creates it.
- The snapshot's `s.SphereGrid` (ffx-rust state API 8, `upstream/ffx-rust/docs/state-api.md` "Sphere grid"): `Open`,
  `Current` (the character), `Cursor` (node index), `Nodes` (x, y, kind, flags; flags bit 8+n = character n
  activated it), `Links` (a, b). Generated C#: `Api/GameStateApi.g.cs` (`SphereGrid`, `GridNode`, `GridLink`).
- The game's sphere grid memory (`upstream/ffx-rust/docs/formats/pc-ui.md`, "Sphere grid helpers", "cursor",
  "panels", "links"): `g_Abmap` → the data; the zoom level byte at `+0x115cc` (`AbmapZoomScale`: 1, 0.5, 0.25,
  0.125); the open list panel in `g_AbmapPad` (`0x01a86108`: panels of 0x340 bytes, the open one's index at
  `+0x2700`, its rows, cursor, first shown, count, entries of 12 bytes at `+0x40` with a locked byte). These are
  **not** in the snapshot yet.
- The game's messages (the tutorial's lines) already show through FFXU's message windows (`Runtime/UI/MessageView.cs`).
- How a native record is added: lane B28's `native/ffx-unity-core/src/overdrive.rs` is the pattern (a plain read of
  the game's records at each update boundary, every read through the arena's mapped-page check, an ABI call, a C#
  reader, tests). Copy its shape, not its content.
- `UiText.Grid(kind)` names a node kind; the game's help line for the node under the cursor is
  `AbmapSetHelpMessage` (pc-ui.md).

## The owner's saves (read-only)

`.scratch/owner-2026-12-05/sphere-grid/ffx_033-al-bhed-ship` and `ffx_034-al-bhed-ship`, in the MAIN tree (copy them
into your worktree's `.scratch/` if you need a relative path; never edit them). Both are on the Al Bhed salvage ship
(map 71), Tidus alone, before Rikku's sphere grid tutorial: talk to Rikku and she takes you through it. To load one
on the test box: `rsync` the file to your lane's folder there (`tools/xleft.sh dir` prints it, e.g.
`x-left:/data/shared/ffxu-runs/sphere-grid`; put it under its `.scratch/saves/`), then
`tools/xleft.sh run ... -- --loadpack=<that path on the box> --assume-focus ...`. Delete your x-left copies when
you're done (`tools/xleft.sh clean --all` removes the lane's folder). Don't read anything in them except by loading
them in the game.

## What to do

Do these in order, one commit each; stop after any step if the next one turns out large, and say so in the report.

1. **Read what's missing (native).** Add to the snapshot, or as a small native record like `overdrive.rs`: the zoom
   level, and the open panel (which one, its rows' text ids or kinds, cursor, first shown, count, locked rows). If
   ffx-rust's state API already carries any of it, use that. Tests for the reader.
2. **A view that follows the cursor.** Draw the grid around the cursor's node at the game's zoom level (the game's
   scale per level: 1, 0.5, 0.25, 0.125), not the whole grid at once. Ease the view toward the cursor and between zoom
   levels (about 0.25 s), smooth between the game's updates (RULES: no 30 Hz steps). Nodes drawn by kind (a
   different colour or mark per sphere kind is enough), activated nodes lit for the current character, the cursor
   ringed, the character's position marked. Keep it UI Toolkit `Painter2D` (as now) unless that can't reach 60 fps.
3. **The panels.** When the game opens a list panel (Use/Move/the sphere list/the abilities list), draw it: the rows
   with names, the cursor row, greyed locked rows, scrolling with the game's first-shown row. Show the game's help
   line for the node under the cursor.
4. **Skippable tutorial.** At the tutorial's start (Rikku's lines, or the game's own tutorial flag if it has one),
   offer "Skip tutorial" the same way FFXU's cutscene skip works (`Runtime/UI/CutsceneSkip.cs`, Ctrl+Shift+Right,
   which fast-forwards and stops at choices). The simplest version: make Ctrl+Shift+Right work inside the sphere grid
   tutorial (today `CutsceneSkip` refuses while `s.SphereGrid.Open`). It must press only what a player would (the
   game's own keys), end with the grid closed and the game in its normal state, and never pick a choice. If the game
   has its own "skip the tutorial?" question, prefer answering it. Write down what you found either way.

Leave for later (the polish lane): 3D or glowing spheres, the grid's own art, animated activation effects, the
character portraits, mouse picking on nodes.

## Checks

- EditMode tests: the panel reader, the view's mapping from game coordinates and zoom to the screen, the skip rule.
- On the test box (`tools/xleft.sh`): load the owner's save, walk to Rikku and talk (or use the game's own keys from
  a self-check), go through the tutorial: pictures at each step (the grid at each zoom level, each panel open), and a
  60 fps clip of the cursor moving and a zoom change. Look at them yourself and describe what you see. Then the skip:
  a run that skips the tutorial and ends back in control on the ship.
- Also open the grid normally (developer save 7 has the field menu; Sphere Grid entry) and check the same view.
- The 3-save sweep (7, 15, 27) stays exact at ×1 (you shouldn't change the game's run).
- Cost: the view's own time per frame with the grid open (`--exclusive`, at most 300 s); under 0.5 ms is fine.
- Gates before you say ready: `tools/native.sh test` (if native changed), `tools/native.sh clippy`,
  `tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed).

## Files you own

`Runtime/UI/SphereGridView.cs` (rewrite freely), new files under `Runtime/UI/SphereGrid/`, a new
`native/ffx-unity-core/src/sphere_grid.rs` and its ABI wiring, `Runtime/UI/CutsceneSkip.cs` (the grid case only), and
your tests. Lanes battle-polish (B28) and message-text (B29) edit other UI files; merge `ffxu-dev` before you start
and again before you say ready. Unity re-saves settings assets during checks: restore them before committing (RULES).

## When done

Commit on `lane/sphere-grid` (one commit per step), then write `.scratch/sphere-grid/REPORT.md` in your worktree: what
you changed (files), each step's checks with their numbers, the pictures and clip paths, what the skip does, and
anything left over. Write the report last: the lead's watcher wakes on it. The lead reviews and lands it.
