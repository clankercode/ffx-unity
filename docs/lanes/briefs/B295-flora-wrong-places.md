# B295 flora-wrong-places: no Remastered greenery on desert sand or in stone tunnels

Owner bug reports (in-game report tool, builds 151-154, Remastered only, at 2×). Read-only copies (report.md,
screenshot.png, map.png, snapshot.txt, player-log-tail.txt) are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

1. `2026-12-13_1741_bika00` (Oasis, map 129): "there is grenery applied to the desert here, but we shouldn't. it might
   be the moss on sand detection. only in remastered. probably due to the remastered foliage/flora stuff."
2. `2026-12-13_2018_bvyt10` (Bevelle, Two Fates / Via Purifico, map 195): "the via purifico should probably not have
   any flora even in remastered, it's meant to be underwater stone tunnels."
3. `2026-12-13_2017_bvyt10` (same room, a cutscene): "the remastered flora obscures this view".

(`2026-12-13_2018_bvyt10_2`, flashing where the waterfall meets the water, is B296's, not this lane's.)

## Do

1. **Find what puts it there.** Remastered greenery comes from `Runtime/Look/Flora/` (moss, vines, ground support,
   path detail) and `Runtime/Look/Foliage/` (rules, grass, mesh copies). For each report, name the piece that draws it
   (moss, grass tufts, vines, foliage copies), which rule let it in (room class, texture/colour test, walk-mesh test),
   and why the rule got it wrong: Oasis sand read as soil/grass, Via Purifico's stone tunnels as a natural outdoor
   place. Earlier lanes to read first: R9 flora, B126 indoor-tufts, B199 flora-rooms, B100 kilika-flora, B141
   foliage-distance (BACKLOG and `.scratch/landed/<lane>/`).
2. **Fix the class, not these two rooms.** Make the rules tell sand, desert and stone/built places apart from green
   ground: e.g. a sand/desert surface test (colour/texture class) that refuses moss and grass, and a room class for
   underwater or built stone tunnels (Via Purifico and its kind) that gets no flora. A per-room list is fine only as
   a last resort for a room the general rule can't read, with a comment saying why.
3. **Census.** Over every field room FFXU can load: the rooms (and surfaces) that lose flora with the new rule and
   the ones that keep it. Check the green places still keep theirs (Besaid, Kilika woods, Macalania forest edges,
   Mi'ihen, Djose, Calm Lands grass, Gagazet's lower slopes as today) and that desert rooms (bika*, the Sanubia sand)
   and stone tunnels/interiors (bvyt Via Purifico, temples, cloisters) have none. Pictures of 6+ rooms before/after
   that you look at yourself, both natural and refused.
4. **Cutscene views:** flora (and any foliage copy) must never block the game's cutscene camera (report 3): check
   the see-through and distance rules for game-camera shots, not only the player's camera.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Flora|Foliage"` (and any class you touch). Tests for the
  rule (sand refused, stone tunnel refused, green ground kept), each failing without its change.
- Live: Oasis and Via Purifico on developer saves or warps (`docs/dev-tools.md`), Remastered and Classic (Classic
  unchanged); pictures you look at yourself.
- Cost: flora build time and per-frame cost no worse (main thread, render, GPU; mean + p95).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flora-wrong-places tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/flora-wrong-places/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- per report: the cause, the change, the class it covers, before/after pictures;
- the census table, the tests (each failing without its change), the cost, the sweep;
- an owner-check text per item.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **The owner's reports** are read-only: read `report.md`, `screenshot.png`, `map.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy their `last-save/`; reproduce on developer saves or warps. If no
  developer save reaches the place, say so in the report and use a warp.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flora-wrong-places`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/flora-wrong-places/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
