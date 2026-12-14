# B334 spectral-keeper: no HP bars on the glyph circles; mines and hit force checked

Owner bug reports 2026-12-14 18:29-18:33 (build 177, `dome02` Cloister of Trials, the Spectral Keeper battle,
Remastered; Lua mods on: capture-helper, encounters, grant-ap; boss bars from B320):
- 18:29: "neither bossbars nor the health bars from encounters counter should show for the circle A/B/C/D/E/F in the
  spectral keeper fight."
- 18:31: "i am not sure that the mines show up in the spectral keeper fight." The owner later said: "the mines for
  spectral keeper do show up i think. i just maybe didn't notice them the first time." Verify; fix only if missing.
- 18:33: "with physical attacks, like the one that just took yuna out ... sometimes it feels like the attacks don't
  have quite enough energy" (the KO ragdoll's push).
- The reports, without their saves, are in the main tree at `.scratch/owner-2026-12-14-e/reports/2026-12-14_1829_dome02/`,
  `_1831_dome02/` and `_1833_dome02/` (`report.md`, `snapshot.txt`, `player-log-tail.txt`). Read the text files only.
  The snapshot lists battler #20 (52000 HP, the Keeper) and #21-#27 (10000 HP each, `Exists: False` for some).

## What we know

- B292 removed monsters the game won't let anyone aim at (cursor flag 0) and empty slots from `ffxu.state.battlers`,
  the `encounters` HP labels and the enemy Overdrive gauges (`--selftest-battle-info=not-target`). The glyph circles
  still show, so they pass that rule: find out what marks them as not real enemies (the monster's own data: flags,
  stats, model, "no HP bar"/"no target window" bits, a script that sets them, how the game's own Scan/Sensor/target
  window treats them).

## Do

1. **Circles.** Reproduce from a developer save (`--battle=F,G,N` for the Spectral Keeper; find its group). List each
   battler with every field that could tell a circle from a fiend. Pick the rule from the game's own data (not a
   monster-id list), apply it in the shared battler list so every consumer (boss bars, encounters, Overdrive gauges,
   capture helper, target hands, outlines, FFXU's battle-menu rows) gets it at once, and census other battles with
   the same kind of object (fix the class: run the rule over every monster in the game's data and list what it hides).
2. **Mines.** In the same battle, check the Glyph Mines are drawn in both looks when the Keeper lays them (log lines +
   one picture each look). If they are, say so in the report; if not, fix it.
3. **Hit force.** Measure the KO ragdoll's push for physical hits (the Keeper's attack, a party Attack) vs magic; if
   physical hits get less than the hit's size calls for, tune it with a rule and a test. Small change only; note it.
4. No per-frame allocations (`AllocCounter`); cost flat.

## Tests

- EditMode rule tests for the circle rule (fail before, pass after), and the B292 rule still passes.
- Live on x-left: `--selftest-battle-info=not-target` in the Spectral Keeper battle with the encounters mod and boss
  bars on: no circle labels or bars, the Keeper listed; pictures in both looks (in `.scratch/`, never in git).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleInfo|BossBar|Modding|Sensor|Encounter|Ragdoll|BattleHud"`.
- Native checks if you touch native code (`tools/native.sh clippy`, `test linux`, `build linux`, `install-unity`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/spectral-keeper tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/spectral-keeper/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the circle rule and its census, the mines finding, the hit-force numbers;
- tests (fail before, pass after), live log lines, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/spectral-keeper`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/spectral-keeper`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
