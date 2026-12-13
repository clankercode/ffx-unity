# B297 minimap-fixes: Al Bhed primers on the minimap; the minimap comes back after small rooms

Owner bug reports (in-game report tool, build 151, Remastered). Read-only copies are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

1. `2026-12-13_1816_bika02` (Sanubia Desert Central, map 137, field): "al bhed primers should be shown on the
   minimap. i'm next to one now."
2. `2026-12-13_1915_azit03` (Home Main Corridor, map 280, a game menu): "after coming out of the small room in Home
   with the chimera and chest and al bhed sphere (for loading primers from a save), the minimap disappeared and isn't
   up anymore (but it was before going in that room)".

## Do

1. **Primers (report 1).** The minimap already marks chests (B58) and save spheres. Find how primers are placed in a
   room (which worker/model, which flag says it was taken) and mark untaken primers on the minimap the same way, with
   the taken state from the game's own flag. Class: every primer in every room, not only bika02; list them in a
   census (room, position, flag) and check a few against the game.
2. **Minimap gone (report 2).** Reproduce leaving the small Home room (and others like it). Find why the minimap
   stays hidden: a room the minimap refuses (no map, too small, indoor rule) leaving a hidden state that the next
   room doesn't clear, a menu or event flag, or the save-sphere menu. Fix the class: the minimap's shown state comes
   from the current room each time, never sticks from the previous one. Check the transitions: small room → corridor,
   battle → field, menu → field, F7, load.
3. Earlier lanes: B12 map, B58 map-chests, B96 minimap-kilika, B214 maplayers-cost.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Map|Minimap"` (and any class you touch). Tests for the
  primer marks and the shown-state rule, each failing without its change.
- Live: bika02 next to a primer (taken and untaken) and azit03 in and out of the small room, on developer saves or
  warps; both looks; pictures you look at yourself.
- Cost: minimap per-frame cost no worse (main thread, GPU; mean + p95).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/minimap-fixes tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/minimap-fixes/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- per report: the cause, the change, the class it covers, pictures;
- the primer census;
- the tests (each failing without its change), the cost, the sweep;
- an owner-check text per item.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **The owner's reports** are read-only: read `report.md`, `screenshot.png`, `map.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy their `last-save/`; reproduce on developer saves or warps. If no
  developer save reaches the place, say so in the report and use a warp.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/minimap-fixes`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`), and after any native change run
    `tools/native.sh install-unity` first (a stale plug-in silently lacks new entry points).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/minimap-fixes/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
