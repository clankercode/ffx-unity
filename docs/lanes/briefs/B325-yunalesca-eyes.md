# B325 yunalesca-eyes: Yunalesca's third form has holes for eyes

Owner bug reports 2026-12-14 12:29 and 12:30 (build 171, Remastered, speed 2×): "yunalesca phase 3 eyes are glitched
(graphically)", then "yunalesca phase 3 eye closeup".
- Place: map 270 `dome06` (Dome · The Beyond), event `do/dome0600`, the Yunalesca battle, her third form.
- The close-up shows the eye openings as holes: through them you see the floor and the room behind her, not an eye
  or the inside of the head. The first picture is a wide shot of the same fight.
- The reports, without their saves, are in the main tree at
  `.scratch/owner-2026-12-14-c/reports/2026-12-14_1229_dome06/` and `.../2026-12-14_1230_dome06/` (`report.md`,
  `screenshot.png`, `snapshot.txt`, `player-log-tail.txt`). Never load or copy their `last-save/`.

## Do

1. **Reach the fight.** Find a developer save and `--battle=F,G,N` for Yunalesca (field record of `dome06`; see
   `docs/dev-tools.md` for `--battle`, and the encounter tables with our tools). Get to her third form: a battle
   self-test flag, `--battle-win`-style stepping, or a Lua/debug path we already have. Say what you used.
2. **Find what's missing.** Compare Classic and Remastered at the same frame. Candidates:
   - a mesh part hidden or culled (B22 hidden parts, B174 backfaces, B191 battle-models, collapsed-bone snap);
   - an eye material drawn with the wrong blend, alpha or render queue (a transparent or additive eye drawn
     before or without the head);
   - a texture or UV animation on the eyes (B59) not applied;
   - the SSAO/depth-normal or outline passes cutting it out.
   Say which, with evidence (pictures, the model's part and material list).
3. **Fix the class, not the instance.** Any monster eye or face part with the same kind of material or part flag
   must be drawn. Census the battle models our tooling can load for the same pattern and list what you checked.
4. Remastered and Classic both right; ×1 to ×4.

## Tests

- An EditMode test for the rule you fix (fails before, passes after).
- Live from your own build: pictures of her third form, both looks, before and after, including a close-up.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode` with the filters for what you touch
  (e.g. `"BattleModel|Backface|HiddenPart|Material|Census"`). Native checks too if you touch native code
  (`tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yunalesca-eyes tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/yunalesca-eyes/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the cause, the fix and the census;
- pictures (paths), tests, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/yunalesca-eyes`. Never edit the main tree, never push, never run
  `tools/wt.sh land`. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yunalesca-eyes`.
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
