review load-anywhere: land
63343f62
# B148 load-anywhere review

Merged `ffxu-dev` (`83b24ff9` -> `037ab38f`), audited native/C# changes against `upstream/ffx-rust` (`ffx-battle`, `ffx-script`, `ffx-system`, `ffx-menu`, `ffx-host`) and fixed all real bugs found.

## Findings and fixes

1. **Missing refusals & battle-leave edge cases** (High, fixed in `9854fdf0`):
   - `native/ffx-unity-core/src/abi/saves.rs:160-226`: `load_eligibility` missed unowned/active save screens and writes (`g_SaveMachineState` `0x00ce_72e8` in `1..=6 | 0x15..=0x1b`, `g_SaveScreenState`/`IsSave`), name entry (`MENU_ACTIVE_MASK & 0x4000`, which previously spammed Cancel for 30 s under the cover), blitzball match (`map == 62`), and battle game over (`END_GAME_OVER != 0 || END_FORCED == 1`, which previously hung 30 s under the input-capturing cover waiting for a button press at `STATUS == 0x1e`). Added refusal codes `8`..`11` across native `abi/saves.rs`, `abi/saves/load.rs:159`, `ffx_unity_core.h:94`, `FfxGame.Saves.cs:51`, `LoadRoute.cs:33`, `SaveRules.cs:13`, and `docs/dev-tools.md:352`.
   - `native/ffx-unity-core/src/battle.rs:1463-1505`: `leave_battle` now refuses during game over and recovers from the `STATUS == 2 && END_FORCED == 3 && (COMMAND_CUE_COUNT != 0 || NUMBERS_SHOWN != 0)` deadlock (e.g. Magus Sisters dismissal inserted at step 2 in `battle_end.rs:757` before `END_FORCED=3` bounces `STATUS` back to 2).
2. **Battle skip on failed/raced loads & F12 devsave bugs** (Critical, fixed in `ad560213`, `4daaec9f`):
   - `native/ffx-unity-core/src/abi/saves/load.rs:89-121`, `abi/saves.rs:493-515`, `SaveController.cs:338-347`: added `ffxu_validate_save_load` (size `0x6900`, playable map, `TkCRC` matching `SaveDataCheckCrc`, target book folder) called before `LoadWait` can ever invoke `RequestBattleLeave` (keeping `ffxu_request_load_pack`'s async CRC contract intact for `abi::core::tests::headless_real_clock_and_besaid_devsave`).
   - `SaveController.cs:40-49,170-189,225-248,350-374`, `LoadRoute.cs:36-49,115-145`: changed `_pendingDev` from `int` to `int?` (fixing `devsave == 0` sticking `LoadCover` for 35 s), validated `1..=110` and non-refused places before showing the cover or leaving a battle, retained fired bytes/wait to retry transient post-battle races (map jump, multi-part battle wave 2, post-battle save screen closed via `CloseSaveScreen`), and fire rather than abort on timeout if a battle was already left and the game is loadable.
   - `StateOverlay.cs:26,69-91,208-215,342-358`: tracked `_devSaveAsked` so `"battle leave: ..."` results don't end polling early and `"err ..."` / timeout calls `LoadCover.Fail()` so the cover never hides an F12 error for 20 s.
3. **Cover fade-in/delay flash, `--no-loading-screen` stick, and B33 skip leak** (Medium, fixed in `64dfd71c`):
   - `LoadingView.cs:171-175`, `LoadCover.cs:34`: snap opacity to `1` immediately when `show && immediate` and mark `LoadCoverRule.Queued` immediate so neither the old room nor battle/movie teardown flashes during the 250 ms fade-in or 0.5 s delay.
   - `LoadingScreen.cs:111-131`: clear `LoadCover` and `GameAudio.LoadDucked` if the game stops and keep ticking `LoadCover.Rule` under `--no-loading-screen`.
   - `Ui.cs:509`: cancel B33 `CutsceneSkip` while `_saveController.LoadWaiting || LoadCover.Rule.Active` so F12 loads don't carry 8x speed into the loaded save.
4. **Stronger self-test parity & screenshot capture** (`b1fb9438`, `5eab8eac`, `0c052bde`, `175938ef`, `63343f62`):
   - `LoadAnywhereTest.cs`: added assertions for gil, play time, music, and zero surviving messages/menus; added `Place.Title` parity check and `--load-anywhere-shots`.

## Checks

- **Before fixes**: `tools/native.sh clippy` 0 warnings; `native.sh test` 346 passed / 0 failed / 2 ignored (5/5 integration, 0 skipped); `unity.sh check` ok; EditMode `"Save|LoadHold|Anywhere|LoadingScreen"` 195 total / 193 passed / 0 failed / 2 skipped.
- **After fixes**:
  - `tools/native.sh clippy` 0 warnings; `build linux` + `install-unity linux` ok (`nm -D` verified `ffxu_load_availability`, `ffxu_request_battle_leave`, `ffxu_validate_save_load`).
  - `tools/native.sh test`: **347 passed, 0 failed, 2 ignored** (+ 5/5 integration tests passed, 0 skipped).
  - `tools/unity.sh check`: ok (`63343f62`).
  - `tools/unity.sh test EditMode "Save|LoadHold|Anywhere|LoadingScreen"`: **201 total, 199 passed, 0 failed, 2 skipped**.
  - Full EditMode suite (`tools/unity.sh test EditMode`): **2094 total, 2084 passed, 0 failed, 10 skipped** (`RealDataIsolation` passed).
  - `x-boss` hidden full 6-state + 10-repeat (`--selftest-load-anywhere --devsave=7`, `5eab8eac`): **PASS** (0 exceptions/errors; Cutscene, Dialogue, Movie, FieldMenu, Battle, MapChange all twice, `0.00 s` black, exact map/story/party/gil/play/music, 0 messages/menus; 10 loads resident `-58.0 MB`, managed `-4.8 MB`, effects `14->14`, filters `0->0`).
  - `x-boss` hidden Title vs Cutscene vs Battle parity (`--load-anywhere-places=Title,Cutscene,Battle --load-anywhere-no-repeat`, `63343f62`): **PASS** (0 exceptions/errors; exact same loaded state from Title code 1, Cutscene code 7, and Battle code 3).
  - `x-left` GPU shots (`--load-anywhere-shots`, `175938ef`): verified `review-shots/load-anywhere-prompt.png` (`"Load Q-1? Leaves this movie; progress since your last save is lost."`, Quick save disabled, Load & Load latest enabled), `load-anywhere-cover.png` (opaque loading cover), and `load-anywhere-loaded.png` (clean Besaid Beach).
  - `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3/3 exact map/update matches, 3/3 within 12/255 (median/worst mean RGB diff `6.896 / 9.315`).
  - `python3 -I tools/check-privacy.py`: clean; IL2CPP audit: no delegates to native, no reflection/emit, no per-frame allocations; `upstream/` untouched.

## Owner check

Open Esc -> Saves in a cutscene, movie, the Triangle menu, and a battle; press Load or Load the latest quick save: the prompt states what it leaves (no quick save promised), the loading screen covers immediately with no flash, and the save loads cleanly. F12 developer saves (1..110) take the same route. Loading is refused with a clear reason on the game's save screen, during name entry, in a blitzball match, and during a battle's game over.

## Follow-ups

- Menus whose exit requires a confirmation dialog (e.g. Sphere Grid's "Leave Sphere Grid? Yes/No") may not close on repeated Cancel taps alone and will hit the 30 s menu-close timeout cleanly (safe: nothing loads and no battle was left). If desired later, add a dedicated close-menu path for Sphere Grid.
- If a battle ends cleanly via `LeaveBattle` and a post-battle cutscene jumps to a new map before the 0.3 s settle fires, the game's own map-entry autosave could write to slot 0 before the queued load overwrites memory (the loaded save bytes were already read beforehand, so the load itself still succeeds). Suppressing `TkInitScene` autosave while a post-battle load is pending could be a small follow-up if ever observed.
