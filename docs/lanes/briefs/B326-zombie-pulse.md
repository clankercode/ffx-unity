# B326 zombie-pulse: Zombie status shows the game's pulsing overlay

Owner bug report 2026-12-14 12:44 (build 171, Remastered, speed 2×, the Yunalesca battle, map 270 `dome06`): "when
characters have the zombie status effect, they should have a pulsing kind of effect over their character like the
base game".
- The report, without its save, is in the main tree at `.scratch/owner-2026-12-14-c/reports/2026-12-14_1244_dome06/`
  (`report.md`, `screenshot.png`, `snapshot.txt`, `player-log-tail.txt`). Never load or copy its `last-save/`.

## Do

1. **Find what the game draws for Zombie.** In the game a status like Zombie tints or pulses the character (a colour
   or light pulse on the model, perhaps an effect program). Find how: the battle status-colour path in the game's
   code or data (read-only `upstream/ffx-rust`, our disassembly tools), and how Classic shows it at the same frame.
   Get Zombie on a party member from a developer save (a monster that casts it, Lua/debug status set, or the
   F12 tools we already have) and say what you used.
2. **Find why FFXU loses it.** Check which status looks FFXU already draws: B193 petrify-look (stone), poison,
   Haste/Slow/Protect/Shell tints, Berserk, Doom. Do they share one path that Zombie misses, or does Zombie use a path
   (a per-vertex colour pulse, a material colour register) that our Remastered characters (HD faces, B158; hair,
   B225/B245; cloth, B208) override?
3. **Fix the class, not the instance.** Every status colour/pulse the game draws on a character or monster must show
   in both looks. List each status you checked and what it looks like now, with pictures.
4. Smooth at ×1 to ×4 (no 30 Hz steps; the owner wants all animation smooth). Cost flat when no status is up.

## Tests

- An EditMode test for the rule you fix (fails before, passes after).
- Live from your own build: a party member with Zombie, both looks, a short clip or picture series showing the
  pulse; the same for two other status looks you touched.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode` with the filters for what you touch
  (e.g. `"Status|Petrify|BattleModel|HdFace|Hair"`). Native checks too if you touch native code
  (`tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zombie-pulse tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/zombie-pulse/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- what the game draws, why FFXU lost it, the fix and the status table;
- pictures/clips (paths), tests, cost, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/zombie-pulse`. Never edit the main tree, never push, never run
  `tools/wt.sh land`. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zombie-pulse`.
  - Developer saves only; never `.scratch/owner-*` saves, never `last-save/`, never `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git: no screenshots, dumps or clips.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
