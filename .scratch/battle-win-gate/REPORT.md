ready 5b1fb4f5e

## Gate and placement
Forced battle wins are gated class-wide at both boundaries (staying in C#/Rust because it enforces an ABI/build-flavour security invariant, not Lua UI):
- **C# (`Interop/FfxGame.cs`, `Interop/NativeMethods.cs`, `Runtime/GameHost.cs`)**: `FfxGame.IsDevBuild` (`#if FFXU_RELEASE && !UNITY_EDITOR`) compiles out `ffxu_request_battle_win` / `ffxu_enable_dev_battle_win` in release builds so `RequestBattleWin()` unconditionally returns `false`. `GameHost` also passes `BuildFlavor.IsDev` into `new FfxGame(BuildFlavor.IsDev)`, and `FfxGame.TryRequestBattleWin(bool, Func<bool>)` implements the pure gate rule. We did **not** move `BuildFlavor` out of `FFXU.Runtime` because `Tests/PlayMode/AllocCounterCensusPlayModeTests.cs` uses `typeof(FFXU.Runtime.BuildFlavor).Assembly` to locate `FFXU.Runtime.Allocation.AllocCounter`.
- **Native (`native/ffx-unity-core/src/{abi/core.rs,game.rs,battle.rs}`, `native/include/ffx_unity_core.h`)**: fail-closed `DEV_BATTLE_WIN` atomic (default `false`), enabled once before `ffxu_start` only by dev builds via `ffxu_enable_dev_battle_win()`, latched into `Game.dev_battle_win` at `Game::start`, and enforced in both `Game::request_battle_win` and `battle::win_battle`.

## Callers (`grep -rn RequestBattleWin unity/FFXUnity/Assets/FFXU`)
All 15 caller files route through `FfxGame.RequestBattleWin()` (`NativeMethods` is internal to `FFXU.Interop`):
- Already `BuildFlavor.IsDev`-gated: `Runtime/Debug/BattleWinShortcut.cs` (:94, :102), `Runtime/Debug/StateOverlay.cs` (:239), `Runtime/Look/Fire/TorchBobSelfTest.cs` (:1194, :1203), `Runtime/Look/Foliage/FoliageSelfTest.cs` (:1430, :1443, :1635), `Runtime/UI/Battle/MultipartBattleSelfTest.cs` (:249), `Runtime/SelfTests/LookSwitchMeshSelfTest.cs` (:370).
- Newly covered by the class gate: `Runtime/Debug/EnemyEditor/EnemyEditorSelfTest.cs` (:278, :288), `Runtime/UI/Battle/BattleMenuUxSelfTest.cs` (:1107), `Runtime/UI/Cloister/CloisterSelfTest.cs` (:552, :712), `Runtime/SelfTests/AbilitiesPageSelfTest.cs` (:437), `Runtime/SelfTests/CutsceneSmoothSelfTest.cs` (:334), `Runtime/SelfTests/ItemsPageSelfTest.cs` (:582), `Runtime/SelfTests/PartyBarsSelfTest.cs` (:466), `Runtime/SelfTests/PartyPickerSelfTest.cs` (:937), `Runtime/SelfTests/PoseSelfTest.cs` (:399).
- **Lua modding (`Runtime/Modding/`)**: audited all `ModHost*.cs` callbacks (`ffxu.request` only exposes `speed`, `pause`, `quick_save`; `ffxu.cheats` only `allowed`, `grant_ap`, `members`). Zero references to `RequestBattleWin` or `ffxu_request_battle_win`, also enforced by `BattleWinGateHasNoDirectImportOutsideInteropAndNoCallerInModding`.

## StatusPageSelfTest under load
Replaced `StatusPageSelfTest`'s 10 s Triangle-menu open timeout (`StallSeconds * 2.0`) and 5 s hard deadlines in `OpenMainOption`, `WaitUntil`, and `TapUntil` with `StatusPageSelfTest.CheckStageWait`: a 5 s no-progress stall check on game updates (`SelfTestProgress.Check`) plus a 45 s stage limit (`SelfTestProgress.CheckElapsed`), naming the failing stage on either hang.

## Tests and mutation checks
- `tools/native.sh clippy`: pass (0 warnings).
- `tools/native.sh test linux`: pass (615/615 core unit tests + all crate/integration tests, 0 failed, 0 game-gated skipped).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: pass; `nm -D` verified `ffxu_enable_dev_battle_win` and `ffxu_request_battle_win`.
- `tools/unity.sh check`: pass (0 errors).
- `tools/unity.sh test EditMode "BattleWin|StatusPage|Cloister|Multipart|NativeExports"`: 39/39 pass (including `NativeExportsTests`).
- **Mutation checks**:
  - Reverting `!allowDevBattleWin` in `FfxGame.TryRequestBattleWin`: `BattleWinGateRefusesReleaseAndPassesDevCalls` failed.
  - Reverting `StatusPageSelfTest.StageLimitSeconds` to `10.0`: `StatusPageSelfTestWaitPassesSlowBoxAndFailsStallOrStageLimit` failed.
  - Reverting `battle::check_win_battle_allowed` to `Ok(())`: `battle::tests::win_battle_refused_outside_dev_build` and `game::tests::request_battle_win_refused_unless_dev_enabled` both failed.

## Live runs on x-left (player synced from `5b1fb4f5e`, `--headless --fresh`)
- `--devsave=7 --bench=battle --bench-seconds=15 --battle-win --assume-focus`: exit 0, `log-scan: ok`; logged `ffx battle-win: requested win (1/1) at update 104 map 70`, `ffx: battle win: ended through game end-of-battle path (END_FORCED=2)`, `ffx battle-win: battle 1 ended cleanly at update 357 map 70 (0 left)`, `ffx bench: PASS`.
- `--selftest-status-page --devsave=7 --assume-focus`: exit 0, `log-scan: ok`; `ffx selftest status-page: PASS PASS status+overdrive modeSwitch=False`.
- `--selftest-items-page --devsave=7 --items-hurt-battle --assume-focus`: exit 0, `log-scan: ok`; logged `END_FORCED=2` and `ffx selftest items: PASS (items=7 keyItems=0 wrongWays=0 stalls=0 screen=1280x720)`.
- `--selftest-party-bars --devsave=15 --party-bars-hurt --assume-focus`: exit 0, `log-scan: ok`; logged `END_FORCED=2` and `ffx selftest party-bars: PASS: party-bars verified (party-bars, screen=1280x720, uiScale=1.00)`. (Initial `--devsave=7` run also won via `END_FORCED=2` but hit its 35 s return-to-field wait on Besaid's post-battle load under 3-way concurrency.)

## Cleanup
- `x-left` and `x-boss` cleaned (`clean --all`).
- Left in `.scratch/battle-win-gate/`: `PROMPT.md`, `STATE.md`, `REPORT.md` only.
