# Lane B137 `room-graph-3d`: the room graph in 3D, with locked and unlocked rooms

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance", "Frame time is work, not the gap" and "Test only what you touched".
- `REQUIREMENTS.md`, the dev tools item: "A fully 3d and navigable room graph, showing not just all locations (and at
  least some rooms) on the world map, but also allows zooming in to a local section of the room graph, warping to any
  of the rooms, seeing what is locked and unlocked".
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`, section 10.2 "The room graph (3D, navigable)".
- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/RoomGraph/README.md` and the code beside it: the graph today.
- The briefs of the lanes that built it: `docs/lanes/briefs/B64-room-graph.md`, `B66-room-warp.md`,
  `B72-graph-keys.md`, and their BACKLOG notes (Dev tools: "Debug launcher › Room graph", "Room graph › Warp").

Write in English. One commit per step (or more).

## What there is

Debug launcher (`~`) › Room graph is a full-screen 2D view (UI Toolkit, `Painter2D`): every field room as a node,
grouped by region boxes placed near Spira world-map anchors, linked by its script exits; pan and zoom; search; a
details card with **Warp here** and an entrance picker; keyboard and pad navigation; self-tests for each. The data
(`RoomGraphData.cs`: rooms, places, regions, exits, entrances, cached per game install) and the warp
(`RoomWarpTracker.cs`, `ffxu_request_map_jump` with its native refusals) are sound. Two things the requirement asks
for are missing: the graph is flat, and nothing says which rooms are locked or unlocked.

## What to do

1. **A 3D view.** Draw the graph as a 3D scene: Spira as a ground (your own stylised terrain and region shapes, or the
   game's world-map picture read from the player's own files at run time; nothing of the game in the repository), the
   regions on it where they lie in the world, and the rooms as 3D nodes over their region, laid out from the exits
   graph and seeded by geography (`RoomGraphLayout.cs` gives a start; a 3D force pass on top is fine). Exits are 3D
   links, one-way ones marked. An orbit camera with smooth zoom levels: all of Spira → one region → one room and its
   neighbours (room labels appear as you zoom in). Mouse (drag to orbit and pan, wheel to zoom), keys and pad, as the
   2D view's controls do now (`RoomGraphNavigation.cs`). Keep the search, the details card, the entrance picker and
   **Warp here** working in the 3D view. Render it with its own camera on its own layer while open; the game keeps
   running underneath as it does now.
2. **Keep the 2D view one key away** (Tab or a top-bar button), with 3D as the default. One data model and one
   selection for both: switching keeps the selected room and the open card.
3. **Locked and unlocked.** Show, for the live save:
   - the current room (highlighted, the view starts there);
   - which rooms the save has been to, if the game keeps that (find out where: the save's map or event flags, the
     airship's destination list, what `GameStateView`/the save readers already expose); say in the report what you
     found and what you used;
   - each exit's state: open, locked (the trigger's story-progress check fails against the live story progress), or
     unknown when the room's event script can't be read for it. Read the condition from the event script (FFXU's Atel
     tooling: `Runtime/Debug/AtelView/`, the native script readers) and evaluate it live; never guess.
   - rooms the warp refuses (the native refusal list) drawn as such, with the reason on the card.
   If reading exit conditions turns out large, do the visited and refused states, write down what the exit
   conditions need, and stop there.
4. **Cost.** No per-frame work while the graph is closed (as now). Open, at 1920×1080 on x-left: main-thread work,
   render thread and GPU (mean, p95, p99) for the 3D view at each zoom level, and the time to open it cold and warm.
   The game underneath should stay above 100 fps.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode 'RoomGraph'` with tests for the 3D layout (every room placed,
  no two nodes on top of each other, regions where the world map has them) and for the lock rules.
- The self-tests pass in the 3D view: `--selftest-room-graph` (plain, `--graph-keys`, `--graph-pad`) and
  `--selftest-room-warp` (plain, `--warp-keys`, `--warp-pad`); see the README for the command lines.
- Pictures on x-left of each zoom level (Spira, Besaid region, one room with its card open) and of the 2D view after
  switching, in `.scratch/room-graph-3d/`.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## When done

Write `.scratch/room-graph-3d/REPORT.md` in the worktree, first line `ready <sha>`: what the 3D view shows and how it
is drawn, the controls, where visited rooms and exit conditions come from (and what stayed unknown), the cost table,
the pictures, and what is left. Commit it with `git add -f` as the last commit, clean your run folders on both boxes,
and stop.
