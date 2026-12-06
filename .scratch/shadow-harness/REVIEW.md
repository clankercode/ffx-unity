review shadow-harness: land with follow-ups
ce4a1807

Reviewed lane C1 (`shadow-harness`) at `ce4a1807` after merging `ffxu-dev` (`08316996` -> `9e9ea182`). Fixed one real pairing bug in `04a9261a`; all checks pass.

## Findings and fixes

- **Fixed (medium): `RoomScriptCheckpoint` cross-room pairing race** (`unity/FFXUnity/Assets/FFXU/Runtime/Shadow/RoomScriptCheckpoint.cs:44-77`, commit `04a9261a`). `AtelDisasm("")` and `AtelDisasm("ctrl:0")` read live guest RAM, not `Snapshot.Update`, and `ctrl:0` runs ~150 ms after the archive parse. Without matching `archive` to `Snapshot.World.Event` or verifying `memory` stayed on the same room, boot transitions (`test20` -> `memochek`) double-counted `memochek.ebp` (and `test20.ebp`) nondeterministically (pre-fix battle run got `914` checks vs lane's `948`, a 34-check swing) and risked comparing one room's C0 script against another room's live `ctrl:0`. Fixed with `SameEvent` on `archive`, `_doneSource` dedup across transient `Map` updates, and `MemoryMatchesRoom` on `ctrl:0`, plus synthetic EditMode coverage in `ShadowTests.cs`. In post-fix live runs, `MemoryMatchesRoom` caught a real boot transition (`test20` -> `348/me/memochek` during `AtelDisasm("")`) as `missing` instead of producing bogus mismatches.
- **Follow-ups (minor, for C2):** `ShadowCheckpoint.cs:13` references `--shadow-lockstep` ahead of C2 implementing it; `IShadowNative` does not yet expose `ffxu_atel_workers` ("ATLW"), which C2 will add alongside lockstep mode.

## Audit summary

- **C0 move:** Four core asmdefs (`Assets/FFXU/Game/{Archive,Atel,Data,Saves}`) have `noEngineReferences: true`, `autoReferenced: false`, and `-nullable:enable`; `game/FFXU.Game.*.csproj` compile the exact same 25 `.cs` files (`EnableDefaultCompileItems=false`, nothing left behind in `game/`). 962 `.meta` files, 0 duplicate/missing/orphan GUIDs. `THIRD-PARTY-NOTICES.md` updated to the new path. Linux player size: `178,669,609` B (`08316996` baseline) vs `178,871,201` B (with lane) = `+201,592` B (`+197 KB`, `+0.11%`; the 5 new DLLs total 194 KB).
- **Comparisons and unsupported fields:** All four checkpoints compare C0's independent VBF decode against independent native answers (`Snapshot`, `ffxu_atel_disasm` + `ctrl:0`, `battle_cameras` + `battle_view`, `ffxu_message_text`). `SaveLoadCheckpoint` (`c.Update > c.RequestResultUpdate`), `BattleStartCheckpoint` (`_parsed.Update == c.Update`), and `MessageCheckpoint` (`ffxu_message_text` checks `current_state.update == update`) are soundly paired. The two unsupported fields (`saveLoad.previousMap`, `saveLoad.storage0.other`) are genuinely absent from `Snapshot`.
- **Mono format bug (`cbe7e6dd`):** Direct hex formatting in `Charset.cs` and `ControlCodes.cs` is correct; 0 remaining `:[^{}]*}}` patterns in `Assets/FFXU/Game/`. The 4 remaining `}}}` strings have no format specifier; extended `ShadowTests.ControlCodesKeepTheirHexArgumentUnderUnitysRuntime` to cover `{wait:4}{name:Tidus}{macro:6:1}` under Mono as well (and confirmed the test fails under Mono without `cbe7e6dd`).
- **Tests and docs:** `ShadowTests` (19/19) and `SyntheticTests` test real comparison/report/C0 code with synthetic data only (no game bytes). `docs/shadow.md` and `game/README.md` are sufficient for C2 to register a checkpoint with `ShadowHarness.Register` in `BeforeSceneLoad`.

## Off-means-off proof

`ShadowHarness.Install()` (`AfterSceneLoad`) checks `GameSettings.Flag("shadow")` and returns immediately when absent: no GameObject, MonoBehaviour, `logMessageReceived` subscription, or per-frame call/allocation.

- **Sweep (`tools/xleft.sh sweep 7 15 27`, `--shadow` off):** `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.903 / 9.281` (`7: 9.281`, `15: 6.903`, `27: 6.669`).
- **Bench (`--bench=besaid --mute --assume-focus`, x-left `--exclusive`, AMD Radeon RX 5700 XT Vulkan, `1861x1024` remastered):**
  - Baseline (`08316996`, without lane): `244.1 fps`, p99 `8.94 ms`; work `3.78/8.04/8.80 ms`, render `0.84/1.16/1.31`, gpu `2.75/3.77/3.79` (mean/p95/p99), 326 draws. `GPU during the run: others 0.5% on average, 0.8% at most (11:54:58 gnome-shell:0.8), over 9 samples; GPU busy 48% on average; shader clock 800-1690 MHz, memory clock 500-875 MHz; box CPU busy 22% on average, 25% at most`.
  - With lane (`04a9261a`, `--shadow` off): `241.9 fps`, p99 `8.99 ms`; work `3.81/8.14/8.76 ms`, render `0.85/1.16/1.29`, gpu `2.77/3.79/3.81` (mean/p95/p99), 326 draws, 0 `ffx shadow:` log lines. `GPU during the run: others 0.5% on average, 0.8% at most (12:04:40 gnome-shell:0.8), over 9 samples; GPU busy 49% on average; shader clock 800-1620 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 28% at most`.
  - Main-thread work delta: `+0.03 ms` mean, `-0.04 ms` p99 (noise; zero per-frame harness work).

## Planted-mismatch report

Scratch edit `SaveState.Gil => U32(GilOffset) + 1` (not committed), run with `--shadow --shadow-strict --shadow-seconds=30 --devsave=7 --language=en --assume-focus --mute` on x-boss:

- Exit code: `1` (`--shadow-strict` works as documented).
- Summary: `ffx shadow: 946 checks, 945 match, 1 mismatch, 0 missing, 2 unsupported (runs: roomScript 3, saveLoad 1)`.
- `shadow-report.json` `firstMismatch`: `update: 33`, `checkpoint: "saveLoad"`, `resource: "ffx_data/gamedata/ps3data/savesforviewer/7"`, `field: "saveLoad.gil"`, `csharp: "666"`, `native: "665"`, `replay: "--shadow --devsave=7 --language=en"`.
- Game unaffected: Besaid (`/map/bsil/bsil00/`) loaded and rendered normally (`12/12 placed character(s) drawing`, 790 updates).

## Shadow runs (hidden on x-boss, `--mute`)

Pre-fix (`9e9ea182`, matching lane counts except battle exposing the 34-check `memochek` race):
- save 7: `946 checks, 946 match, 0 mismatch, 0 missing, 2 unsupported (runs: roomScript 3, saveLoad 1)`
- save 15: `866 checks, 866 match, 0 mismatch, 0 missing, 2 unsupported (runs: roomScript 3, saveLoad 1)`
- save 27: `782 checks, 782 match, 0 mismatch, 0 missing, 2 unsupported (runs: roomScript 3, saveLoad 1)`
- save 7 `--battle=8,0,4`: `914 checks, 914 match, 0 mismatch, 0 missing, 2 unsupported (runs: battleStart 1, roomScript 2, saveLoad 1)`
- `--selftest-message-fade`: `368 checks, 368 match, 0 mismatch, 0 missing, 0 unsupported (runs: message 7, roomScript 5)`

Post-fix (`04a9261a`, all with `--shadow-strict`, all exit 0):
- save 7: `912 checks, 912 match, 0 mismatch, 0 missing, 2 unsupported (runs: roomScript 2, saveLoad 1)`
- save 15: `832 checks, 832 match, 0 mismatch, 0 missing, 2 unsupported (runs: roomScript 2, saveLoad 1)`
- save 27: `748 checks, 748 match, 0 mismatch, 0 missing, 2 unsupported (runs: roomScript 2, saveLoad 1)`
- save 7 `--battle=8,0,4`: `939 checks, 939 match, 0 mismatch, 1 missing, 2 unsupported (runs: battleStart 1, roomScript 3, saveLoad 1)` (`missing`: `test20` jumped to `348/me/memochek` during `AtelDisasm("")` before `ctrl:0` read)
- `--selftest-message-fade`: `309 checks, 309 match, 0 mismatch, 1 missing, 0 unsupported (runs: message 7, roomScript 4)` (same boot transition caught cleanly)

## Cost (post-fix runs with `--shadow` on)

- `saveLoad`: 6.2–10.7 ms active (2 calls), 3.4–5.4 ms across ~2580–3480 idle calls (~1.3–2 µs/call).
- `battleStart`: 5.9 ms active (2 calls), 2.4–5.9 ms idle.
- `message`: 5.5 ms active (6 calls, max 5.0 ms), 1.8–6.4 ms idle.
- `roomScript`: 260–470 ms active total (max 128–349 ms per room, dominated by B68's native disassembly + `ctrl:0`); never runs with `--shadow` off and did not break or stall room loads on any save.

## Checks

- `tools/game.sh build`: 0 warnings, 0 errors.
- `env -u FFX_GAME_DIR tools/game.sh test`: Passed 12, Skipped 4, Failed 0 (Total 16).
- `FFX_GAME_DIR=... FFX_RUST_CLI=... tools/game.sh test`: Passed 15, Skipped 1 (`CoreSaveTest`), Failed 0 (Total 16).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test` (pre-fix `9e9ea182`): Total 1315, Passed 1308, Failed 0, Skipped 7 (`ShadowTests` 18/18).
- `tools/unity.sh test` (post-fix `04a9261a`): Total 1316, Passed 1309, Failed 0, Skipped 7 (`ShadowTests` 19/19).
- `tools/unity.sh build linux64` (into scratch `FFXU_PLAYER_DIR`, removed after): `FFXU build linux64: Succeeded (0 errors)`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleaned `.scratch/review-player`, `.scratch/review-baseline-player`, and remote run folders on both `x-boss` (507 MB) and `x-left` (343 MB).
