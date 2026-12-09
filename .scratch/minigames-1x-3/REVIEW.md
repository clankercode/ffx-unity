review minigames-1x-3: land
5d92a2c5

# B177 minigames-1x-3: independent review

Reviewed `lane/minigames-1x-3` after merging `ffxu-dev` (`2c377c33` -> `72d2172b`), audited all 10 changed files, disassembled and verified all 391 non-`psvcn_` event scripts (329 map-table + 62 others) and 361 monster scripts, fixed ABI/header doc drift (`3d5d0459`), added conveyor lifecycle and short/odd-script unit tests (`5d92a2c5`), and verified with native tests, Unity checks/EditMode, live x-boss runs, and x-left `sweep 7 15 27`.

## Findings and fixes

1. **Fixed (`3d5d0459`) — Header, Rust ABI doc, and `GameHost.cs` omitted reason 9 / `=b177` (`native/include/ffx_unity_core.h:154-158`, `native/ffx-unity-core/src/abi/minigame.rs:10-12`, `unity/FFXUnity/Assets/FFXU/Runtime/GameHost.cs:192-193`).**
   - `FfxGame.Minigame.cs:16-18` documented reason `9` (Bevelle conveyor) and controller/worker bits for `1, 5, 7, 8 and 9`, while `ffx_unity_core.h` and `abi/minigame.rs` still stopped at reason `8`, and `GameHost.cs:193` omitted `=b177` from its profile comment.
   - Fix: updated all three comments to match. `ffxu_minigame_state` remains `u32` with no ABI change (`nm -D` exports `T ffxu_minigame_state`).

2. **Fixed (`5d92a2c5`) — Missing conveyor end-boundary, real `bvyt1100` lifecycle, and malformed-script unit tests (`native/ffx-unity-core/src/minigame.rs:1161-1256`).**
   - Bytecode proof on `bvyt1100 w15 e7` (3,678 lines):
     - Before sign confirm and after fall-off/restart (`jmp l0` -> `l2` wait): precedes first junction arm `WorkerTriggerSetActive(41, 1)` -> outside `conveyor_rides`.
     - All 7 intermediate stations (`l19, l23, l44, l75, l81, l83, l87`) and the final-floor finish park (`l90` -> `l92`): all 8 `ControlEnable` (`0x005d`) calls immediately enter `WaitFrames(1)`-only loops, all 8 cut out by `subtract(..., &idle)`.
     - All 3 blinking-arrow timing junctions (`l29, l45, l64`) call `FpRun`/`SfxPlay`/`MapSpriteWait`, so they remain inside `conveyor_rides` at ×1; active unsteered top-track looping stays in `w0 e6 l8` while `w15 e7` waits on `op_77` (explaining why the unsteered self-test holds ×1 until timeout).
     - Leaving the room (`w55 e4` `MapChange`, `w56 e4` `MapJump`) or loading a save unloads `bvyt1100`; battle/pause/stopped states are gated by `is_worker_running`.
   - Fix: extended `a_director_that_arms_held_pad_junctions_is_a_conveyor_ride_but_not_at_its_stations` for `0` and entry-end boundaries, added `short_and_odd_scripts_do_not_panic_in_any_marker`, and added game-gated `bevelle_conveyor_ride_excludes_start_stations_and_finish_park`.

3. **Verified (no code change needed) — Class markers, census, native safety, self-test isolation, and B163/B170 preservation.**
   - Independent census across all 391 `.ebp` event scripts and 361 monster scripts confirms zero false positives and zero misses of the same class:
     - Reason 7 (`challenge_loops`): `mtgz0700 w22` (e6 ring throw; untimed e7 excluded) + `sins0500 w7..w22` (inner `l71` falling loop; outer `WaitForever` excluded; `sins0600`/`sins0700` untimed boss prompts excluded).
     - Reason 8 (`patrol_ranges`): `mcyt0000 w11..w16` (e7 walking entry only; stationary `bika0300 w8..w10` and non-character `azit0300`/`klyt0000`/`lchb*`/`zooo0000` excluded; `maca0100`/`maca0200` are cutscenes).
     - Reason 9 (`conveyor_rides`): `bvyt1100 w15 e7` only (no cloister pedestals, other cloisters, shops, save spheres, cutscenes, or non-chase guards match).
   - Native safety & cost: read-only, bounds-checked, zero per-update allocations after warm-up, `catch_unwind`-guarded, IL2CPP-safe.
   - Self-test flags (`--minigame-confirm-any`, warp retry, `FirstWindow`) are active only under `--selftest-minigame`; `--cloister-skip=off` is documented in `docs/dev-tools.md:1098-1101`.
   - Note on report wording: `REPORT.md:32,84` described `MinigameSpeed.ReasonName` as the toast text; in fact `PauseView.cs:113,519` keeps B163/B170's fixed on-screen toast (`"Game speed ×1 for the mini-game"`) and 2 s restore, while `ReasonName` is written to `Player.log` (`ffx minigame: x1 for the conveyor ...`).

## Checks (at `5d92a2c5`)

| Check | Result |
|---|---|
| `tools/native.sh clippy` | exit 0, 0 warnings |
| `tools/native.sh test` | core 426 passed / 0 failed / 2 ignored; integration 1+1+1+1+2+2+1 passed; 0 game-gated skipped |
| `tools/native.sh build linux && install-unity linux` | built & installed; `nm -D`: `0000000000c28560 T ffxu_minigame_state` |
| `tools/unity.sh check` | `FFXU compile ok` |
| `tools/unity.sh test EditMode "Minigame\|GameSpeed\|Speed"` | 40/40 passed, 0 failed |
| `tools/unity.sh build linux64` | `Succeeded (0 errors)` |
| Live x-boss: devsave 71, map 306 (`bvyt1100`, `--cloister-skip=off`) | ×2 before sign confirm (`u75..u660`), dropped on confirm (`ffx minigame: x1 for the conveyor (state 0x000f0009)`), held ×1 (`u1437..u1558`), 0 log errors; scan mean 32.5 µs, p50 29.2 µs, p99 71.7 µs (`20261210-005739-3936058.log`) |
| Live x-boss: devsave 71, map 182 (`bvyt0400`, walking) | PASS: 30 s at ×2, no hold, 0 log errors; scan mean 15.2 / 13.5 µs, p50 12.6 / 12.8 µs (`20261210-005833-3935975.log`) |
| `tools/xleft.sh sweep 7 15 27` (x-left) | 3/3 PASS, 3/3 exact map/update matches, median/worst mean RGB diff 6.896 / 9.321 |
| `python3 -I tools/check-privacy.py` | clean |

## Owner check

At ×2, enter Inside Sin's icicle room (`sins0500`), the Macalania Temple escape (`mcyt0000` guards), Gagazet's First Trial (`mtgz0700` ring throw), or the Bevelle Cloister conveyor (`bvyt1100`, confirm the start sign). Each should show the toast `"Game speed ×1 for the mini-game"`, drop to ×1 while active (and at the conveyor's blinking-arrow junctions), and return to ×2 about 2 s after ending (including at the conveyor's stations, after a restart to the sign, and on the final floor). Other Bevelle cloister rooms, cloister pedestals, shops, and normal walking stay at ×2.

## Follow-ups

None blocking. Live end-to-end return-to-×2 during `bvyt1100` (needs steering past a junction) and live entry into `mtgz0700` ring throw / active `mcyt0000` patrol remain proven by the bytecode census and native unit tests rather than automated self-tests.
