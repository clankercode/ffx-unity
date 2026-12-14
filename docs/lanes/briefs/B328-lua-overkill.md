# B328 lua-overkill: Lua mods read every enemy's overkill threshold, and whether Sensor is active

Owner request (2026-12-14), on B319's follow-up "Lua `battlers[i].overkill` with HP's visibility rule":
"lua mods should be able to access it all the time, but should also be able to know if sensor is active (and it's
okay to have helpers that only return when sensor is active)".

**Starts after B320 boss-bars lands.** B320 (API 14) adds `raw_hp`, `raw_max_hp` and a boolean `overkill` (the kill
was an overkill, or the threshold is spent) to each enemy in `ffxu.state.battlers` / `enemies`, and reads `+0x5a4`
and `+0xf60` in `native/ffx-unity-core/src/battle.rs`. Build on that; don't duplicate it.

## Where things are

- Native: `src/sensor.rs` (B319) reads the targeted/scanned monster's threshold `+0x5a4` (0 under `NO_OVERKILL`),
  the party-Sensor flag and `NO_OVERKILL`. `src/battle.rs` (B320) reads `+0x5a4`/`+0xf60` per monster.
- C#: `Runtime/Modding/ModState.cs` (`ModBattler`), `ModRuntime.cs` (`Fill`, the `_scanned` set, `Revealed`),
  `ModHost.Api2.cs` (`Battler`: `revealed`, and `hp`/`mp` read `nil` when not revealed), `SensorModel.cs`
  (`PartySensor`, `NoOverkill`).
- Docs: `docs/modding.md` (or wherever API 14 is documented); the API version constant.

## Do

1. **Always available (raw):** on each enemy, a number field for the threshold, e.g. `overkill_threshold` (`+0x5a4`;
   0 when the battle has `NO_OVERKILL`). Keep B320's boolean `overkill` as it is. Also the live counter if it is
   cheap, e.g. `overkill_left` (`+0xf60`, what the current action still needs). Use names that sit well next to B320's
   `raw_hp`/`raw_max_hp`, and say in the docs that these ignore Sensor.
2. **Whether Sensor is active:**
   - battle-wide: `ffxu.state.sensor` (true when a party member in battle has Sensor; `SensorState.PartySensor`);
   - per enemy: keep `revealed` (Sensor, or Scan has shown it) and add `scanned` (Scan has shown it);
   - `ffxu.state.no_overkill` (the battle forbids overkills).
3. **Sensor-gated helpers:** fields that read `nil` unless the enemy is revealed, as `hp` does: e.g. `overkill`-style
   `sensor_overkill` (the threshold, or `nil`). A small helper such as `ffxu.battle.overkill(i, { sensor = true })`
   is fine if it reads better; pick one shape and document it with an example.
4. **The class, not the instance:** list which other battler numbers mods can only get gated today (HP, MP, max HP/MP,
   statuses, elements?) and which have a raw counterpart after B320. Add raw counterparts where they are missing,
   with the same naming rule, so every gated value has an always-available twin plus the `revealed` flag. Write the
   table into the docs.
5. Values update only when they change (the existing `Same`/`was` pattern); no per-frame strings or tables
   (`AllocCounter`).
6. Bump the API version if this adds fields (API 15), with the version notes the other API bumps have.

## Tests

- Native tests for any new reads (threshold, counter, `NO_OVERKILL`, party actors read 0).
- EditMode tests: the raw fields are set for unrevealed enemies; the gated helper is `nil` until revealed and the
  number after; `sensor`/`scanned`/`no_overkill` follow the snapshot; no allocation on a steady frame.
- A Lua test mod in the EditMode tests that reads all of them.
- Live: one battle on x-left from a developer save, with and without Sensor (the B319 self-test saves: devsave 10/52
  with Sensor, 6 without), logging the fields from a test mod. No pictures needed.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Modding|Sensor|BattleInfo|ModHost"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lua-overkill tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/lua-overkill/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the fields and helpers added, with the gated/raw table;
- tests, live log lines, sweep and follow-ups;
- an owner-check line ("try in build NNN: …", e.g. a sample mod that prints them).

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/lua-overkill`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **You must not read image files.**
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lua-overkill`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. `upstream/`, ffx-rust, Steam and the game folder are read-only.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
