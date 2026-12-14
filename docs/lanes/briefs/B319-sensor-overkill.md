# B319 sensor-overkill: the Sensor box shows what an overkill needs

Owner request (2026-12-14): "the sensor info that comes up above command input menu in battle (says weaknesses,
brief status line info, etc), that should show overkill damage requirement too."

## Where things are

- **Native:** `native/ffx-unity-core/src/sensor.rs` reads the Sensor/Scan state at each update's boundary (read-only,
  nothing written to the game) and packs it (`State`, `target_hp`/`target_max_hp` ~line 127, packed ~line 407). The
  file's header lists every game rule it follows; keep that style.
- **C#:** `Runtime/UI/Battle/SensorModel.cs` (`SensorState`, unpacks at ~line 168, `TargetHpText`),
  `Runtime/UI/Battle/SensorView.cs` (the aiming info box and the Scan popup, both looks), `SensorSelfTest.cs`,
  `Tests/EditMode/SensorTests.cs`.
- **The game's overkill rule** (read `upstream/ffx-rust`, read-only):
  - The monster's threshold is actor `+0x5a4` (kernel monster stat `overkill`, `ffx-kernel/src/schema.rs` ~545).
  - `ffx-battle/src/save_param.rs` ~646-652 and ~734 copy it into the overkill counter `+0xf60`.
  - `after_damage.rs` ~933 takes HP damage off `+0xf60`.
  - `death.rs` ~525: a death is an overkill when `+0xf60 <= 0` and the `NO_OVERKILL` global (`0x0112a914`) is 0.
  - Find out exactly when `+0xf60` is reset (each action? only at battle start?). That decides what "needed" means:
    the threshold itself, or what a killing blow still needs now. Write the rule you found, with function names
    and line numbers, in the `sensor.rs` header.

## Do

1. **Read it.** Add the target's overkill threshold (and the counter, if it makes a better live number) to
   `sensor.rs`'s `State` and the packed bytes. Only for a single monster target, under the same visibility rules as
   HP (party Sensor plus not hidden from Sensor, or already Scanned). Grow the packed layout at the end; the C#
   reader must refuse a short buffer as it does now. Add native tests, using the existing test memory.
2. **Show it** in the aiming info box, as one short line beside or under the HP line, in both looks:
   - e.g. `Overkill 1,234`, with the same number format as HP;
   - if what is needed now differs from the threshold, show that number and say in the report which you chose and
     why;
   - no line when the battle has no overkills (`NO_OVERKILL` set), or the threshold is 0;
   - Scan's popup gets the same line next to Strength/Magic.
   The box must not grow wider or jump while aiming moves between monsters. Text is built only when a number
   changes (no per-frame strings; `TargetHpText` shows the pattern). Labels go through the same text path the box's
   other labels use, so they can be translated later.
3. **Tests:**
   - native: the threshold and counter read back, and are hidden when Sensor is off and the target isn't Scanned;
   - C#: the unpacking, the line's text (including thousands separators and 0/hidden cases), and no new
     allocations once the text is built (`AllocCounter`);
   - each new test fails without its change.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Sensor|BattleMenu|BattleHud"`.
- Live on x-left from your own build (`tools/unity.sh build`, `tools/xleft.sh sync`): the Sensor self-test
  (`SensorSelfTest`, the developer save it uses) PASS in both looks, its log line now carrying the overkill number,
  and that number equal to the monster's kernel value. You may not read images: leave a picture of the box in each
  look in `.scratch/sensor-overkill/` for the reviewer and describe what the log proves.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sensor-overkill tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/sensor-overkill/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the game rule you found, what the
line shows and why, the files changed, tests, live results, sweep, follow-ups and an owner-check line ("try in build
NNN: …"). Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- You must not read image files.
- Work only in `/data/projects/ffx-unity-wt/sensor-overkill`. Never edit the main tree, never push, never run
  `tools/wt.sh land`. `upstream/` and ffx-rust are read-only. Nothing is written to game memory.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sensor-overkill`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder and Steam are read-only. No GPL/LGPL.
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
  - Batch tool calls; never poll in short loops (the model provider rate-limits).
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
