# B445 room-flags: report

Branch `lane/room-flags`. Commits:
- a817118e7: API 34 room flags reader, edit and the Room Flags mod.
- 370399108: live self-test.
- This report.

## Cause of the closed Via Purifico gate

The gate is the game's own one-way flag, not an FFXU bug.

In room 198 (`bv/bvyt0900`), the line sensor w65 sets save+0x1f8 (script var v9) to 1. Once that flag is 1, the room's scripts keep map object 8 (bound to w21, the gate) closed. Nothing in the room ever sets it back to 0. The owner had reached this side through the B66 room warp, so the flag held its "already passed" value from the story, and the gate stayed shut behind them.

No FFXU code writes this byte; I checked every save-block writer in native/ and Runtime/. So there is nothing in FFXU to fix for every room. The fix for every room is the tool.

Census across all rooms (`native-census.log`): `room_flags census: 329 rooms, 35 flags, 20 one-way`. That is 20 door, gate or lift flags that no script in their room ever clears. Any of them can trap a warped or edited save the same way.

## What changed

**Native** (`room_flags.rs`, new):
- Disassembles the running room's event script.
- Finds every save byte that a worker tests before it moves, opens, closes or hides a map object. It uses the object a worker is bound to (`WorkerSetType4`).
- Lists each flag with:
  - its value
  - the values the script compares it with
  - its readers and their effects
  - its writers
  - whether it is one-way
- The scan is cached per event. Nothing runs per frame.

**Native** (`save_editor.rs`):
- New op `set_room_flag {map, save_offset, value, reload}`.
- It refuses another room, an offset that is not one of the listed flags, and a value that is not a byte.
- With `reload`, it re-enters the room by the save's entrance through `map_jump`, so the room's scripts place the object again.
- New state `room_flags`, plus the C header.

**Mod API 34** (`ModHost.Api34.cs`, `docs/modding.md`):
- `ffxu.save.room_flags()`: read-only, nil when no game is loaded.
- `ffxu.cheats.save_set_room_flag(map, save_offset, value[, reload][, done])`: cheat-gated and queued for the frame boundary.

**Room Flags mod** (`StreamingAssets/mods/room-flags`, off by default):
- Shows a "Room" section with a Refresh row.
- Shows a "Door, Gate and Lift Flags" section declared `cheats = true`. Each flag is one row: `Set v` and `Set v & reload` for up to three values. The row description names the flag's readers and writers.
- Refreshes on `map_loaded` and when the Esc menu opens. It does no per-frame work.

**Self-test** `--selftest-room-flags` (`RoomFlagsSelfTest.cs`, `docs/dev-tools.md`): drives Esc › Mods like a player would, sets the gate flag to 1 and reloads, then sets it to 0 and reloads. It checks the save byte, that the room reloaded, and that map objects moved, and it takes pictures.

## Tests: red, then green

**Native** (logs in `.scratch/room-flags/logs/`):
- `native-red.log`: 5 room_flags tests FAILED before the scanner existed.
- `native-red-edit.log`: 5 FAILED, the 3 save_editor room_flag edit tests plus 2 scanner tests, before the edit op.
- `native-green.log`: 10 passed, 0 failed.
- `native-clippy.log`: clean.

**Unity EditMode**, filter `SaveEditor|Modding|RoomWarp|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
- Red: `logs/unity-red.xml` and `unity-red.log`, total 7, failed 7. This is the new `SaveEditorRoomFlagsTests` with the API 34 hooks stubbed.
- Green: `logs/unity-green.xml` and `unity-green.log`, 276 passed, 0 failed, 0 skipped.
- `tools/unity.sh check`: `logs/unity-check3.log` says "FFXU compile ok". This ran after the self-test was added.

## Live evidence

Run on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/room-flags`, developer save 73 (map 198, entrance 2):
`--selftest-room-flags --devsave=73 --mods --language=en --assume-focus --mute`

- **Run 1** (`live/run1-detect-fail.log`): FAIL, "room did not reload within 10 s". The edit worked and the room did reload. The reload simply finished while the Esc menu was still closing, so the test's MapLoading check missed it. The self-test now also treats the event frame dropping back to 0 as a reload.
- **Run 2** (`live/run2-pass.log`): PASS.
  `room 198: save+0x1f8 0 -> 1 (Set 1 & reload) -> 0 (Set 0 & reload) from Esc › Mods; objects moved closed->open: obj 7 Δ39.9`
  - The reloads were seen: event frame 52 → 0 and 141 → 0.
  - The native log shows `applied SetRoomFlag {... value: 1, reload: true}` and then `value: 0`, both with `"reloaded":true`.
  - The log scan found 0 exceptions.

Pictures in `live/`:
- `02-mods-before-close.png` and `04-mods-before-open.png`: the Room Flags page. It shows "Room 198 bv/bvyt0900, entrance 2: 4 flags" and the row `Object 8 · save+0x1f8 = 0 · one-way` with its buttons.
- `01-field-start.png`, `03-field-gate-closed.png` and `05-field-gate-open.png` all show the field at entrance 2. **The gate is not in the game camera's frame there, so these three pictures look the same.** The proof that the gate moved is the object transform: one map object moved 39.9 units between closed and open, and back. The pictures do not show it.

The x-left run folder was cleaned afterwards (255 MB).

## Cost

- No per-frame work.
- The scan runs once per event script and is cached by event. The mod reads it on map load, when Esc opens, after an edit, or on Refresh.
- The edit is one queued byte write at the frame boundary, plus an optional `map_jump`.
- With the mod off, nothing new runs.

## Follow-ups

1. Room warp (B66) and room graph: warn, or offer a reset, when the target room has a one-way flag set that keeps a door shut on the side you arrive on. That stops the trap from happening, instead of only offering the fix.
2. Object numbering: the view's object key for the gate showed as `obj 7` (Δ39.9), while the script binds the gate to object 8. They are probably off by one, or the view uses its own index. Check this before showing object numbers anywhere next to the flag labels.
3. Make the self-test picture show the gate. Free-cam to the gate, or use an entrance where the gate is in frame, so the pictures prove it too.
4. Rows are capped at 30 a room, because the mod is limited to 32 actions. No room in the census comes close (35 flags over 329 rooms).

## Owner check

> Via Purifico gate (B445): in Settings › Mods, turn on "Room Flags" and "Allow cheat mods". Load a save in the
> Via Purifico room where the gate closed behind you, open Esc › Mods › Room Flags, and on the row
> "Object 8 · save+0x1f8 = 1 · one-way" press "Set 0 & reload". The room reloads and the gate is open again.
> Other rooms list their door, gate and lift flags the same way.
