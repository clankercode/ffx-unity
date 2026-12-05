# Lane B72 `graph-keys`: the room graph and Warp with keyboard and pad

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane. Small to medium.

## Why

The room graph (`~` › Room graph, lane B64) and its Warp button (lane B66, landed be47e9f) are mouse-only: pan by
drag, zoom by wheel, pick a room by click, Warp by click. The review of B66 named it as the first follow-up
("Warp can't be reached by keyboard or pad"). The other dev tools (the launcher, the operations menu, the test
helper) all work with keys and a pad. REQUIREMENTS: "Full mouse (and tap) support" and a "fully 3d and navigable room
graph ... warping to any of the rooms".

## What is there (read it first)

- `Runtime/Debug/RoomGraph/README.md` (files, controls), `RoomGraphView.cs` (the view; input around lines 320-390:
  Esc/pad East/Select close, F fits, C centres), `RoomGraphLayout.cs` (node positions), `RoomWarpTracker.cs`
  (`RoomWarpRules`: the entrance picker's rules).
- The search box already jumps to a match on Enter.
- The operations menu (`Runtime/Operations/OperationsMenu.cs`) and the launcher (`Runtime/Debug/Launcher/`) show the
  house style for keys and pad: ↑↓/W/S/d-pad move, Enter/Space/pad South apply, Esc/pad East back.

## What to build

1. **A selected room** (a ring on the node, the hover card shown for it), starting on the current room when the graph
   opens. Arrow keys / WASD / d-pad / left stick move the selection to the nearest room in that direction (by screen
   angle within about ±45°, nearest first; across regions too). The view follows the selection when it nears the edge.
2. **Pan and zoom without a mouse:** the right stick pans, the triggers (or `-`/`=` and PageUp/PageDown) zoom around
   the selection. Keep F (fit) and C (centre on current); add pad equivalents (for example Y fits, R3 centres).
3. **Open and act on the card:** Enter / Space / pad South pins the details card for the selected room. On the card,
   ↑↓ walk its rows (the entrance picker, the exits list, Warp here), Enter applies (an exit row selects that room; the
   entrance picker cycles with ←→), Esc / pad East unpins the card (a second Esc closes the graph, as now). Warp keeps
   its greyed state and reason when refused; the warning text stays.
4. **Search from the keyboard:** `/` focuses the search box (pad: Select is close today, so use pad North or a hint
   row); ↓ from the box walks the matches, Enter jumps.
5. **The hint line** at the bottom lists the keys for the current state (graph / card / search), with pad glyphs when
   a pad was the last input (`ButtonGlyphs` as other screens use).
6. **The README's Controls section** and `docs/dev-tools.md` updated.

The mouse keeps working exactly as now; a mouse move hands the selection back to hover.

## Checks

- EditMode tests: direction picking (a fixed layout: nearest in each direction, ties, no room that way), card row
  walking and the entrance cycle, the hint text per state.
- The room-graph self-test grows a keyboard path: `--selftest-room-graph --graph-keys` opens the graph, moves the
  selection by arrows to a known neighbour, opens its card, walks to Warp, checks it is offered or greyed with a
  reason, closes with Esc twice, and checks the game has control. Then `--selftest-room-warp` with a keyboard-only
  warp (`--warp-keys`): pick a room by search, Warp by Enter, arrive with control. Hidden x-boss runs, one x-left run.
- A virtual pad run of the same (the input system's test device or a `Gamepad` added at run time, as other
  self-tests do).
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`; the sweep
  (`tools/xleft.sh sweep 7 15 27`) stays exact.
- Cost: nothing per frame while the graph is closed (as now).

## Files you own

`Runtime/Debug/RoomGraph/` (the view, a new small input/selection class if it helps, the self-tests, README), its
tests, and the room graph's part of `docs/dev-tools.md`.

Other lanes now: live-look (B67; `GameSettings`, looks), hidden-power (B69; native pacing), atel-view (B68;
`Runtime/Debug/AtelView/`, one launcher entry), click-to-move (B70; `GameInput.cs`), frame-audit (B71; bench code,
`docs/performance.md`), falling-water (R10). If you need a hook in their files, say so instead of editing them.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only; never an owner save; a warp in a test runs on a
developer save in the test box's own data folder.

## When done

Write `.scratch/graph-keys/REPORT.md` in the worktree: the key and pad map per state, pictures of the selection, the
card with Warp selected and the hint line (keys and pad), the self-test runs, the checks with their numbers. Commit on
`lane/graph-keys`.
