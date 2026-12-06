review atel-vm: land
5dc0b0f3

Reviewed `lane/atel-vm` from head `8ae326d6` (ready `24e57743`), merged `ffxu-dev` (`ecbba5ff` -> `fc13306c`), fixed four issues, added opcode coverage and unit tests through `5dc0b0f3`, and re-verified all builds, tests, sweep, off-means-off bench, live lockstep runs, and planted faults.

## Findings & fixes

- `fc13306c` — Merged `ffxu-dev` (`ecbba5ff`, `docs/lanes/BACKLOG.md`).
- `951d70f8` (`native/ffx-unity-core/src/abi/atel.rs`, `src/atel_shadow.rs`) — Wrapped `ffxu_atel_shadow_log` in `catch_unwind` so no panic can cross FFI; guarded the `INSIDE` thread-local flag in `on_script_run`/`on_decode_signal` with an RAII `InsideGuard` Drop guard; cleared `LOGS` in `atel_shadow::register` so a second boot cannot see stale records.
- `255d5e7d` (`unity/FFXUnity/Assets/FFXU/Runtime/Shadow/ShadowHarness.cs`) — Released the `GameHost` lockstep pause hold in `OnDestroy()` so teardown without `Finish()` never leaks a hold; recorded `_stepAsked`/`_stepAt` even when `Step(1)` is refused so `Hold()`'s 1 s retry recovers instead of stalling at `snapshot.Update == _lastUpdate`.
- `1cd193a8` (`unity/FFXUnity/Assets/FFXU/Game/Atel/Vm/AtelVm.cs`, `game/README.md`) — Checked both `M.U8(pc)` and `saved` for bit `0x80` in `AtelVm.Breakpoint` to match `ffx-rust`'s `atel_fetch_command_main`; updated `game/README.md` for the widened `--shadow-plant=N` behaviour.
- `5dc0b0f3` (`game/FFXU.Game.Tests/AtelReplayTests.cs`, `AtelVmTests.cs`, `AtelLogReplay.cs`, `AtelVmCheckpoint.cs`, `AtelVmShadowTests.cs`) — Fixed `AtelReplayTests.OffsetOf` record lengths for `'N'` (20) and `'F'` (21) with a new `'F'` mutation test; added per-opcode hit tracking (`OpcodeCounts`, `atelVm.opcodesSeen`); added focused `.NET` tests covering previously untested opcodes, x87 comparisons/float ops, stack overflow/underflow, storage areas 0–6, breakpoints, `REQ`/party/wait-state-2, `0x79`, `0x7a`, and end callbacks; added a lockstep ATLW comparison test in `AtelVmShadowTests`.

## Audit summary

- **Interpreter fidelity**: Line-by-line check of `AtelVm`, `X87`, `AtelLayout`, and `AtelMemory` against `upstream/ffx-rust` (`ffx-script/src/vm/{exec,mod,bridge,bridge/run,bridge/signal}.rs`, `ffx-bridge/src/x87.rs`) matched operand order, signs/widths, x87 NaN propagation/comparisons/truncation, signal list ordering, and level slots (after fixing `Breakpoint`'s fetch bit in `1cd193a8`). `AtelMemory.Forget` has a benign wraparound edge at `addr >= 0xffffffc0` or `len == 0` (unreachable for guest addresses).
- **Record honesty & safety**: `AtelLogReplay` keeps its own `AtelMemory` across calls/updates (`--shadow-reseed` off by default). Only external-call (`A` / previously-seen `S`) and outside (`S` on first touch) diffs are copied (`takenBytes.call`/`outside`/`new`/`resync`); every interpreter write is checked against `W` (`computedBytes`). Overlaps are genuine native writes over interpreter bytes (the 8 stack-pop/flag sites such as `0x0042`, `0x0241`). `RawMem` routes through `ffx-host`'s arena (no unsafe pointer reads past a line). `THIRD-PARTY-NOTICES.md` credits `ffx-rust` (MIT OR Apache-2.0); `upstream/` is untouched; no game bytes are committed (`Fixtures/atel-shadow.bin` is synthetic from `atel_shadow.rs`'s unit test).
- **Lockstep & docs**: Lockstep parks on the boundary observer after `snapshots`, `atel_stall`, and `atel_shadow` file their data, releasing cleanly across title, menus, room changes, and battles; sweep `7 15 27` is exact. `docs/shadow.md` and `game/README.md` document the record, replay, `IAtelHost`, `computedBytes`/`takenBytes`, and slice-2 scope clearly enough for slice 2 to start directly.

## Off-means-off proof & cost

Without `--shadow`, `ffxu_enable_atel_shadow` is never called: `atel_shadow::register` and `observe` return after one relaxed atomic load at boot (nothing chained, no observer added), and `ShadowHarness.Install` creates no `GameObject`.

x-left `--exclusive` devsave 7 (`--bench=besaid`, Vulkan, RX 5700 XT, 1861x1024):
- Before (build 064 clean run r2): `290.3 fps; work 3.14/4.87/5.31 ms, render 0.83/1.14/1.28 ms, gpu 2.43/3.88/3.92 ms` (`GPU during the run: others 0.5% avg, 1.0% max; box CPU busy 34% avg, 44% max`).
- After (reviewed `5dc0b0f3`): `294.3 fps; work 3.10/4.86/5.41 ms, render 0.81/1.13/1.23 ms, gpu 2.40/3.80/3.84 ms` (`GPU during the run: others 0.4% on average, 0.9% at most, over 9 samples; GPU busy 51% on average; shader clock 800-1955 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 32% at most`; 0 shadow log lines).
- `roomScript` cost under `--shadow` (save 7): first room `test20` pays one-time archive map-table load (`92.7 + 0.8 ms` native, `18.4 ms` C# read/parse, `2.3 ms` compare); settled rooms stay under 30 ms (`memochek`: `0.7 + 0.4 ms` native, `0.3 ms` parse, `0.1 ms` compare = `1.5 ms`; `bsil0000`: `7.3 + 11.8 ms` native, `8.6 ms` parse, `5.8 ms` compare = `33.5 ms` total, `19.1 ms` native).

## Four live lockstep runs (x-boss hidden, `5dc0b0f3`)

All ran with `FFX_NO_STEAM=1 --shadow --shadow-lockstep --shadow-strict --shadow-seconds=90 --mute --language=en --assume-focus`:

| run | exit | updates (missed) | workerChecks | instructions | calls (matched) | mismatches | reseeds | natives | computed B | taken B (call / outside / new / resync) | overlap B |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| save 7 | 0 | 2,240 (0) | 148,155 | 185,880 | 297,403 (all) | 0 | 0 | 6,357 | 1,613,714 | 16,489 / 611,531 / 84,544 / 0 | 6,630 |
| save 15 | 0 | 2,230 (0) | 123,338 | 202,507 | 247,473 (all) | 0 | 0 | 17,649 | 1,597,124 | 22,449 / 504,900 / 70,848 / 0 | 17,796 |
| save 27 | 0 | 2,284 (0) | 99,302 | 101,312 | 199,231 (all) | 0 | 0 | 468 | 917,962 | 985 / 409,002 / 61,632 / 0 | 618 |
| save 7 + battle 8,0,4 | 0 | 2,259 (0) | 149,492 | 6,084 | 665,809 (all) | 0 | 0 | 897 | 3,370,744 | 1,806 / 489,964 / 102,400 / 0 | 1,142 |

## Planted-fault reports

1. **`--shadow-plant=1000` (save 7, lockstep, strict, 45 s)**: exit `1`; `418,617` checks (`418,616` match, `1` mismatch, `0` missing, `1,064` updates, `0` reseeds, `30 B` resynced). Plant noted once (`planted at update 32: worker 8 pc 35485427: op 06(1, 1) = 1, planted 0`). First mismatch: update `32`, `Script_Run(w=0x35492890, mode=0, callbacks=1)`, path `atelVm.instruction`, C# `34` vs native `2f`, trail `3547ce76:33 0043 354853bf:35 0076 354853c2:2c 354853c3:30 35485423:2e 0001 35485426:29 35485427:06 35485428:56 0002 3548542b:34`. Flips a real computed compare before `56 0002`; game ran on unaffected.
2. **Hand-planted scratch fault (uncommitted, reverted)**: shifted `AtelVm.Jump` target by `+1` once after `Instructions >= 2000` on save 7 (lockstep, strict, 45 s): exit `1`; `405,619` checks (`405,618` match, `1` mismatch, `0` missing, `1,034` updates, `135,525` calls with `135,524` matched, `0` reseeds, `50 B` resynced). First mismatch: update `33`, `Script_Run(w=0x35418670, mode=0, callbacks=1)`, path `atelVm.instruction`, C# `3b` vs native `2e 0b3b`, full 16-instruction trail (`353fcd38:2e` … `353fcd60:30 353fce59:3b`). Game unaffected.

## Opcodes never executed in the four live runs

Across all four live saves, **37 / 123** opcodes (`0x00`–`0x7a`) executed: `01, 02, 03, 05, 06, 07, 0a, 0b, 0e, 0f, 14, 19, 1f, 20, 22, 25, 27, 29, 2c, 2d, 2e, 2f, 30, 33, 34, 35, 36, 38, 3c, 56, 57, 58, 59, 5c, 6a, 77, 79`.

**86 / 123** opcodes never executed live:
- **Covered by unit tests (`AtelVmTests.cs`)** (36): `00, 04, 08, 09, 0c, 0d, 10, 11, 12, 13, 15, 16, 17, 18, 1a, 1c, 1d, 1e, 21, 23, 24, 26, 28, 2a, 2b, 37, 39, 3e, 40, 5a, 5f, 68, 6d, 75, 76, 7a`.
- **Covered by reading against `ffx-rust` (`run.rs`/`signal.rs`, sharing tested family arms)** (50):
  - `1b, 41, 42, 43, 44` (error opcodes: `SetError(0); Stay`)
  - `31, 32, 55` (jump arm shared with live `30, 56, 57`)
  - `3a, 3b` (party `REQSW`/`REQEW`; party lookup tested via `39`, wait state 1 via `37`)
  - `3d, 3f, 54` (`ExecReturn` forms cancelling above popped level / `0`; `ExecReturn` & `CancelSignals` tested)
  - `45, 46, 47, 48, 49, 4a, 4b, 4c, 4d, 4e, 4f, 50, 51, 52, 53` (`REQ`/`REQSW`/`REQEW` gated & tag/level variants; `RegisterMain`/`WithoutSameTag`/`WithoutSameLevel` tested)
  - `5b, 67, 69` (int register indices sharing `59..5c`/`67..6a` arm with tested `59, 5a, 5c, 68, 6a`)
  - `5d, 5e, 60, 61, 62, 63, 64, 65, 66, 6b, 6c, 6e, 6f, 70, 71, 72, 73, 74` (float register indices sharing `5d..66`/`6b..74` arm with tested `5f, 6d`)
  - `78` (party wait-queued state 2; preserves `IsSignalQueued` before `to >= 0`; `77` and `PartyWorker` tested)

## Checks

- `tools/game.sh build && tools/game.sh test`: 0 errors, 0 warnings; **47 passed, 0 failed, 4 skipped**.
- `tools/native.sh build linux && install-unity && test && clippy`: build + install ok (`ffxu_enable_atel_shadow`, `ffxu_atel_shadow_log` exported); **294 passed, 0 failed, 3 ignored** (291 unit + 3 integration); clippy clean.
- `tools/unity.sh check`: `FFXU compile ok`, exit 0.
- `tools/unity.sh test EditMode 'AtelVmShadowTests|ShadowTests'`: **25 passed, 0 failed, 0 skipped** (`.scratch/unity-EditMode.TwRCdV77.xml`: 5 `AtelVmShadowTests`, 20 `ShadowTests`).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS** (exact map/update match; mean RGB diff `9.469 / 6.906 / 6.667`).
- Four hidden x-boss lockstep runs + two planted runs: all expected verdicts (see tables above).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Box cleanup: `x-left` cleaned (`347M` removed), `x-boss` cleaned (`563M` removed).
