# B296 water-looks: Oasis water reflects its trees; no flashing where waterfalls meet water

Owner bug reports (in-game report tool, builds 151-154, Remastered). Read-only copies (report.md, screenshot.png,
map.png, snapshot.txt, player-log-tail.txt) are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

1. `2026-12-13_1737_bika00` (Oasis, map 129, field): "in this scene at least, the water should reflect the
   surroundings like trees (in the classic view, it looks like reflections because there's a tree sprite under the
   water upside down)".
2. `2026-12-13_1957_bvyt00` (Bevelle, Tower of Light, map 205, cutscene, 1×): "the waterfalls here can have flashing
   water clouds".
3. `2026-12-13_2018_bvyt10_2` (Bevelle, The Two Fates, map 195, cutscene, 2×): "the waterfall bits here where it
   falls into the other water can have like flashing textures".

## Do

1. **Reflections (report 1).** Find why Remastered water at bika00 doesn't show the trees: is it reflections off for
   this room class, screen-space reflection missing off-screen objects, the trees' layer/material not in what the
   reflection reads, or the game's own upside-down tree sprite hidden by our water? Earlier lanes: R11 water, B127
   water-2, B142 water-3, B164 water-edges, B186 fx-reflections (BACKLOG and `.scratch/landed/<lane>/`). Fix it
   for the class (every Remastered water surface whose room has reflectable scenery), not for bika00 alone. Keep the
   game's own mirrored sprite visible where our water would hide it, if that is the cause.
2. **Flashing foam (reports 2 and 3).** Find what flashes where falling water meets a pool: falling-water (R10)
   foam/cloud sprites, splash effects, z-fighting between our water plane and the game's foam, a texture animation
   stepping at game speed, or depth/sort order changing frame to frame. Say which, then fix the class (every
   waterfall foot), with smooth animation (no 30 Hz steps).
3. **Census.** Rooms with water and a waterfall foot or nearby scenery: which change and which don't; Classic
   unchanged.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Water|FallingWater|Reflection"` (and any class you touch).
  Tests for each fix, each failing without its change.
- Live: bika00, bvyt00 and bvyt10 on developer saves or warps (`docs/dev-tools.md`), Remastered and Classic; pictures
  and a short 60 fps clip of each waterfall foot before/after that you look at yourself.
- Cost: main thread, render, GPU (mean + p95) no worse than today beyond ~0.1 ms.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/water-looks tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/water-looks/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- per report: the cause, the change, the class it covers, before/after pictures;
- the census;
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
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/water-looks`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`), and after any native change run
    `tools/native.sh install-unity` first (a stale plug-in silently lacks new entry points).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/water-looks/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
