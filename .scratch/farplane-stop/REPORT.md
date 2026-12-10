ready cd8bae3d

# B220 farplane-stop — Report

## Summary

Fixed the Farplane entrance stop (`unported address 0x00638f50` called from `YnMapChain_clearBit0_0091a200` / Atel native `0x802d`, and its sibling `0x00638f80` / native `0x802c`), audited all 6,055 call targets across all 25 ported crates in `upstream/ffx-rust` (confirming zero other `mov ecx, [global]; jmp` thunks were missed), and added a full stopped-game recovery screen so FFXU never leaves the player on a dead black screen with stuck menus when the native game thread ends.

## Changes

### Native (`native/ffx-unity-core`)
- `native/ffx-unity-core/src/scene_thunks.rs:1-633`:
  - Registered `0x0063_8f50` (`PhyreScene_resetMapObjects_thunk_00638f50` → `0x0065_f0e0` `PhyreScene_resetMapObjects_0065f0e0`) and `0x0063_8f80` (`PhyreScene_linkMapObjects_thunk_00638f80` → `0x0066_f380` `PhyreScene_linkMapObjects_0066f380`) as `Conv::Cdecl`, 0-word `Port::Exec` entries in `Table` (`register`, lines 28–60). Each loads `ecx = [0x00cc_b9d8]` (`g_PhyreScene`), returns `0` if null, else calls the ported `thiscall` method (`call_on_global`, lines 84–90), with a one-time stderr trace per thunk (`scene_call_clear` / `scene_call_set`, lines 92–106).
  - Unit tests (`lines 139–175`): fake scene + null scene for both thunks, plus `register_adds_both_scene_thunks_to_host_table`.
  - Census test (`census_ported_call_targets_against_table`, lines 523–632): walks every call target across all 25 crates in `ffx-host-ports/Cargo.toml` against `ffx_host::ports::table()` + `scene_thunks::register`, resolves `jmp rel32`, `jmp [iat]`, and `ffx_host::leaf` shapes against `FFX.exe`, and asserts `0` unregistered `mov ecx, [global]; jmp` thunks and exact remaining count (`60`).
- `native/ffx-unity-core/src/lib.rs:60`: wired `mod scene_thunks;`.
- `native/ffx-unity-core/src/game.rs:597-718, 987, 1075-1091`:
  - Registered `crate::scene_thunks::register(&mut table)`.
  - Added `not_running_reason()`: returns `"the game stopped"` once booted (`shared.is_some()`), `"the game has not booted"` otherwise (replaces `"game is not running or has not booted"` for map-jump, pause, step, and boundary jobs).
  - Added `FFXU_STOP_GAME_AT` frame-boundary observer (`lines 1075–1091`) that triggers `Stop::Failed("stopped on purpose (--stop-game-at=...)", 0)` after the given wall seconds.
- `docs/upstream/ffx-prender-scene-thunks.md:1-21`: upstream write-up for `0x00638f50` / `0x00638f80` and the census check.

### Unity (`unity/FFXUnity/Assets/FFXU`)
- `Runtime/UI/GameStoppedView.cs:1-459`:
  - `GameStoppedRules` (lines 18–180): headline formatting (`"The game stopped: <reason>"`), plain-text report builder, relaunch argument builder (preserves persistent flags, strips one-shot/test flags, adds `--loadpack` + `--loadpack-book` for Load a save or `--skip-opening` for Return to title), `TryRelaunch` (standalone process relaunch with injectable test override; clear Editor refusal), and `SaveRefusalMessage`.
  - `GameStoppedView` (lines 186–459): full-screen recovery UI with `"The game stopped: <reason>"`, details box, four actions (`Load a save`, `Return to title`, `Copy report`, `Quit`), keyboard / mouse / gamepad input, and both Modern and Classic looks (`SyncLook`).
- `Runtime/UI/UiOrder.cs:37`: added `"game-stopped-layer"` to `FrontNames` behind `pause-layer`, `saves-layer`, and `pc-report-layer`.
- `Runtime/GameHost.cs:23-26, 214-216, 278-334`: tracks `GameStopped`, `StoppedReason`, `StoppedReport`; forwards `--stop-game-at=SECONDS` to `FFXU_STOP_GAME_AT`; on `!game.IsRunning`, detaches audio, releases held inputs, records reason/report, and keeps ticking `Ui.TickStoppedInput` instead of freezing all UI input.
- `Runtime/UI/Ui.cs:32-37, 283-287, 346-355, 474, 505-525, 830, 1046-1052, 1074, 1110-1246`: installs `Stopped`, switches to `TickGameStopped` / `TickStoppedInput` when `host.GameStopped`, keeps `PauseView` (Esc/F10), `AnywhereLoadView` (`OpenStoppedSaves` / `CloseStoppedSaves` / `RelaunchWithSave`), and look sync (F7) alive; refuses `SaveNow` with `"Saving is unavailable: the game stopped."` and disables Quick save in the Saves page with `"The game stopped"`.
- `Runtime/UI/PauseView.cs:389-424, 657-722, 816`: keeps Esc and F10 working while `host.GameStopped` (forces `_warm = true` if stopped early, disables game-running-only rows `Features`, `Parameters`, `Rename`, never gets stuck).
- `Runtime/Saves/SaveController.cs:154`: refuses `Save` with `GameStoppedRules.SaveRefusalMessage` when `!game.IsRunning` (never raw stack).
- `Runtime/Debug/BugReports.cs:292, 358, 530`: allows `Insert` when `host.GameStopped`, bypasses `NoPicture` gate, and records `the game stopped (<reason>)` in report mode.
- `Runtime/Debug/RoomGraph/RoomGraphView.cs:2680-2688`: reports `"The game stopped"` when stopped (not `"game is not running or has not booted"`).
- `Runtime/Operations/BuiltInRows.cs:45-93`: plain stopped-state messages for Speed/Pause/Step/Save, and `Load` opens `Ui.OpenStoppedSaves()`.
- `Runtime/Debug/StateOverlay.cs:106-109, 223-233`: shows `GAME STOPPED: <reason>` in summary and refuses devsave/battle actions cleanly.
- `Runtime/SelfTests/GameStoppedSelfTest.cs:1-402`: `--selftest-game-stop` (walks stopped screen, Copy report, Save refusal, RoomGraph/MapJump refusal, both looks, Esc twice, F10 Settings open/close, Load a save + Back + relaunch args, Return to title relaunch args, Insert bug report) and `--selftest-farplane` (walks Up from save 210, plays Farplane entrance cutscene to control on map 257, walks South out to map 175).
- `Tests/EditMode/GameStoppedTests.cs:1-146`: 6 EditMode unit tests covering `GameStoppedRules`, `GameStoppedView` states/inputs/looks, and `UiOrder`.

## Missing Call-Target Census (All 25 Ported Crates)

Walked all 25 crates listed in `upstream/ffx-rust/crates/ffx-host-ports/Cargo.toml` against `ffx_host::ports::table()` + `FFX.exe` `.text` (`jmp rel32`, `jmp [iat]`, `ffx_host::leaf::decode`, `store_wrapper`):

- **Before (`ffx_host::ports::table()` alone):** 6,055 distinct code targets → 5,805 table, 140 leaf, 48 import thunks, **62 missing** (**2** `mov ecx, [global]; jmp` thunks: `0x00638f50` and `0x00638f80`).
- **After (`+ scene_thunks::register`):** 6,055 distinct code targets → **5,807 table**, 140 leaf, 48 import thunks, **60 missing** (**0** `mov ecx, [global]; jmp` thunks).
- Checked `https://github.com/finalpantasy/ffx-rust` (dual-licensed `MIT OR Apache-2.0`, inspected read-only in `.scratch/` and deleted after inspection): it has not registered `0x00638f50` or `0x00638f80` either; of the 60 remaining targets, it has ported two (`0x0076c320` `CDfileSize_CD` and `0x00a412b0` `POccluderGeometryObject::Get`).

### Remaining 60 Missing Targets (Non-Lua: 17; Lua 5.2 API: 43)

| Address | Symbol / Const | Callers | Where reached in-game |
|---|---|---|---|
| `0x004358e0` | `PUSH_CLASS` | `ffx-pother-a/src/m5p_scripting_more.rs:347` | Phyre Lua scripting (`phyre_index`); unused by FFX (Atel-driven) |
| `0x00481940` | `GRID_ASSIGN_8` / `SHADOW_ASSIGN_8` | `ffx-prender/src/m5r_o.rs:598`, `m5r_q.rs:651` | Phyre Lua script accessor copy-out; unused in play |
| `0x00496aa0` | `GRID_ASSIGN_10` / `SHADOW_ASSIGN_10` | `ffx-prender/src/m5r_o.rs:603`, `m5r_q.rs:652` | Phyre Lua script accessor copy-out; unused in play |
| `0x005f35b0` | `PHYSICS_WORLD_FIX_B` | `ffx-prender/src/wp5f.rs:987` | `physics_fix_worlds`; only if a Phyre physics world array is populated |
| `0x005f56a0` | `PHYSICS_WORLD_FIX_A` | `ffx-prender/src/wp5f.rs:986` | `physics_fix_worlds`; only if a Phyre physics world array is populated |
| `0x006058e0` | `SET_AFTER_POSITION` | `ffx-prender/src/wp5f.rs:201` | `set_position_then` (Phyre audio/physics component) |
| `0x00674100` | `GRID_GET` | `ffx-prender/src/m5r_o.rs:595` | Phyre Lua script accessor (`grid_get_value`); unused in play |
| `0x00678580` | `SHADOW_GET` | `ffx-prender/src/m5r_h.rs:318` | Phyre Lua script accessor (`shadow_copy_out`); unused in play |
| `0x006aae40` | `LIGHTING_SET_POINT_LIGHT_RANGE` | `ffx-graphic/src/state.rs:385` | `lighting_set_point_light_range`; not wired to any `ported!` shim (oracle-only) |
| `0x006b6410` | `SECTION_VECTOR_REALLOCATE` | `ffx-prender/src/wp5f.rs:238` | `section_vector_grow`; only if Phyre section vector exceeds initial capacity |
| `0x006b7140` | `TEXANIM_LINE` | `ffx-prender/src/m5r_o.rs:499` | `texanim_text`; PS2/Phyre debug text overlay |
| `0x0076c320` | `CD_FILE_SIZE_CD` / `FILE_SIZE_CD` | `ffx-sg/src/m5main3_cd.rs:148,193`, `ffx-system/src/m5b_hdd.rs` | Legacy PS2 CD read path (non-VBF); ported in `finalpantasy/ffx-rust` |
| `0x0092cf10` | `SCENE_DEBUG_OVERLAY` | `ffx-prender/src/wp5g.rs:493` | `yn_scene_step`; PS2 debug GUI overlay (gated on debug flags) |
| `0x00932e90` | `SHUTDOWN` | `ffx-prender/src/l6_map6.rs:119` | `menu_proc`; PS2 debug menu shutdown |
| `0x00949960` | `NEW_NOTHROW` | `ffx-system/src/m5a_vfs.rs:189` | `new_vfile`; fallback allocation only if >15 VBF files are open simultaneously |
| `0x00949b02` | `RANGE_CHECK_FAILURE` | `ffx-glue-other/src/h4_f4.rs:171`, `h4_l3.rs`, `l7_vfx.rs`, `ffx-pcui` (+8 files) | MSVC `__report_rangecheckfailure`; only on stack buffer overrun |
| `0x00a412b0` | `OCCLUDER_GET` | `ffx-system/src/m5b_pc.rs:296` | `POccluderGeometryObject::Get` Phyre script accessor; ported in `finalpantasy/ffx-rust` |

**43 Lua 5.2 C API functions (`0x0094ac00`–`0x009540f0`):** called only from Phyre Engine's unused Lua scripting layer (`ffx-pother-a/src/m5p_scripting_*.rs`, `l10_print.rs`, `ffx-pload/src/m5p_registry_load_a_*.rs`, `ffx-prender/src/m5r_{b,f}.rs`, `ffx-system/src/m5a_files.rs`), never entered in FFX gameplay:
- `0x0094ac00` (`LUA_CHECKSTACK`), `0x0094adc0` (`LUA_CREATETABLE`), `0x0094ae50` (`LUA_GC`), `0x0094b030` (`LUA_GETFIELD`), `0x0094b080` (`LUA_GETGLOBAL`), `0x0094b0d0` (`LUA_GETMETATABLE`), `0x0094b130` (`LUA_GETTABLE`), `0x0094b160` (`LUA_GETTOP`), `0x0094b310` (`LUA_ISSTRING`), `0x0094b350` (`LUA_ISUSERDATA`), `0x0094b450` (`LUA_NEWUSERDATA`), `0x0094b4d0` (`LUA_PCALLK`), `0x0094b5a0` (`LUA_PUSHBOOLEAN`), `0x0094b5c0` (`LUA_PUSHCCLOSURE`), `0x0094b690` (`LUA_PUSHINTEGER`), `0x0094b6c0` (`LUA_PUSHLIGHTUSERDATA`), `0x0094b6e0` (`LUA_PUSHLSTRING`), `0x0094b730` (`LUA_PUSHNIL`), `0x0094b750` (`LUA_PUSHNUMBER`), `0x0094b850` (`LUA_PUSHVALUE`), `0x0094b8b0` (`LUA_RAWEQUAL`), `0x0094ba30` (`LUA_RAWSET`), `0x0094bbb0` (`LUA_REMOVE`), `0x0094bc30` (`LUA_SETFIELD`), `0x0094bc80` (`LUA_SETGLOBAL`), `0x0094bce0` (`LUA_SETMETATABLE`), `0x0094bd90` (`LUA_SETTABLE`), `0x0094bdc0` (`LUA_SETTOP`), `0x0094bf00` (`LUA_TOBOOLEAN`), `0x0094bf60` (`LUA_TOINTEGERX`), `0x0094bfc0` (`LUA_TOLSTRING`), `0x0094c040` (`LUA_TONUMBERX`), `0x0094c0a0` (`LUA_TOPOINTER`), `0x0094c1b0` (`LUA_TOUSERDATA`), `0x0094c1e0` (`LUA_TYPE`), `0x0094c210` (`LUA_TYPENAME`), `0x0094c980` (`LUAL_CHECKLSTRING`), `0x0094c9e0` (`LUA_CHECKNUMBER`), `0x0094cd50` (`LUA_ERROR`), `0x0094d280` (`LUA_LOADBUFFERX`), `0x009506b0` (`LUA_CLOSE`), `0x009506d0` (`LUA_NEWSTATE`), `0x009540f0` (`LUA_OPENLIBS`).

## Farplane Repro & Verification (Both Looks)

Ran `--selftest-farplane` on `x-left` (`--headless`, Vulkan) with save 210 (`--loadpack`), walking forward ~2 m on map 257 (`/map/ikai/ikai01/`, story 1132), letting the cutscene play through to control (story 1138), then walking South back out to map 175 (`/map/ikai/ikai00/`):

- **Modern look** (`.scratch/xleft/20261210-160842-1510610.log`, exit `0`, `log-scan: ok`, 0 exceptions):
  - `ffx: scene_thunk 0x00638f50 -> resetMapObjects (scene=0x32e510f0)` (native `0x802d` clear side)
  - `ffx: scene_thunk 0x00638f80 -> linkMapObjects (scene=0x32e510f0)` (native `0x802c` set side)
  - `FFXU farplane selftest PASS: sawMap257=True, left257=True, finalMap=175 (/map/ikai/ikai00/), story=1138, look=modern`
  - 0 unexpected `"the game thread ended"` lines (only clean `WM_CLOSE` on self-test exit).
- **Classic look** (`.scratch/xleft/20261210-160847-1513774.log`, exit `0`, `log-scan: ok`, 0 exceptions):
  - `ffx: scene_thunk 0x00638f50 -> resetMapObjects (scene=0x32e510f0)`
  - `ffx: scene_thunk 0x00638f80 -> linkMapObjects (scene=0x32e510f0)`
  - `FFXU farplane selftest PASS: sawMap257=True, left257=True, finalMap=175 (/map/ikai/ikai00/), story=1138, look=classic`
  - 0 unexpected `"the game thread ended"` lines.

## Stopped-Game Screen & Self-Test

Ran `--selftest-game-stop --stop-game-at=4 --devsave=7 --assume-focus` on `x-boss --headless` against final build `a997e0b7` (`.scratch/xleft/20261210-161828-1823846.log`, 16 s, exit `0`, `log-scan: ok`, 0 exceptions):
- Game thread stopped on purpose at 4 s (`stopped on purpose (--stop-game-at=4) (eip 0x00000000)`).
- Stopped screen opened with `"The game stopped: stopped on purpose (--stop-game-at=4) (eip 0x00000000)"`, toggled Classic/Modern look cleanly.
- `SaveNow` refused with plain message `"Saving is unavailable: the game stopped."` (no raw stack).
- `MapJumpRefusal` returned `"the game stopped"` (not `"has not booted"`).
- `Copy report` succeeded (`"Report copied to clipboard."`).
- `Esc` twice opened `PauseView` and closed it cleanly back to the stopped screen (not stuck).
- `F10` opened Settings and `Esc` closed it cleanly.
- `Load a save` opened the saves browser, `Esc` returned cleanly to the stopped screen, and loading a save produced relaunch args with `--loadpack=<save> --loadpack-book=anywhere`.
- `Return to title` produced relaunch args with `--skip-opening`.
- `Insert` opened `BugReports` while stopped and `Esc` cancelled it cleanly.

## Checks Run

- `tools/native.sh clippy`: **pass** (`0` warnings with `-D warnings`).
- `tools/native.sh build linux` & `tools/native.sh install-unity linux`: **pass** (verified `PhyreScene_resetMapObjects_thunk_00638f50`, `PhyreScene_linkMapObjects_thunk_00638f80`, `FFXU_STOP_GAME_AT` in installed `.so`).
- `tools/native.sh test linux --lib`: **507 passed, 0 failed, 2 ignored, 0 skipped** (includes all 4 `scene_thunks` tests + call-target census).
- `tools/unity.sh check`: **pass** (`FFXU compile ok`, post-merge check on `cd8bae3d` as well).
- `tools/unity.sh test EditMode "GameStopped|PauseView|SaveLoad|RoomGraph|SaveGuard|SavesMenu"`: **101 passed, 0 failed, 0 skipped** on `a997e0b7` (`.scratch/unity-EditMode.DfKW3wX1.xml`).
- `tools/xleft.sh sweep 7 15 27` on `a997e0b7`: **3/3 PASS, 3/3 exact map/update matches** (save 7: mean `9.181`, 19.1 s; save 15: mean `6.891`, 22.8 s; save 27: mean `6.681`, 19.9 s; median/worst `6.891` / `9.181`).
- `python3 -I tools/check-privacy.py`: **clean**.

## Lua API Note

This work stayed in Rust and C# because the thunk fixes live in the native function table (`ffx-host`) and the stopped-game recovery screen must remain operable when the native game thread (and game-backed Lua hooks) has terminated.

## Cleanup

- Deleted `farplane-210` from every remote box (`x-left:/data/shared/ffxu-runs/farplane-stop/farplane-210` and checked `x-boss`).
- Cleaned run folders on both boxes: `tools/xleft.sh --host x-left clean --all` (freed 503 MB) and `tools/xleft.sh --host x-boss clean --all` (freed 249 MB).
- Removed temporary `.scratch/finalpantasy-ffx-rust` clone and scratch scan scripts. Kept cited logs in `.scratch/xleft/`, `.scratch/sweep/`, `.scratch/unity-EditMode.DfKW3wX1.xml`, and `.scratch/farplane-stop/REPORT.md` (and left the lead's read-only `.scratch/farplane-stop/saves/farplane-210` untouched).

## Owner Check

- **Farplane entrance & exit:** Load save 210 (Guadosalam / Farplane entrance, story 1132) in both Modern and Classic looks, walk forward ~2 m to start the Farplane cutscene, and confirm it plays through to control on the Farplane (story 1138) without going black or stopping, and walking back out leaves the Farplane cleanly.
- **Stopped-game recovery:** Launch with `--stop-game-at=5` (dev flag) to trigger a deliberate game-thread stop. Confirm the `"The game stopped: …"` screen appears (try toggling look with F7), test **Copy report**, press **Esc** twice and **F10** / **Esc** (pause/settings open and close without getting stuck), press **Insert** (bug report opens), open **Load a save** (save list works, Quick save says `"The game stopped"`, picking a save restarts into it, **Back** returns to the stopped screen), and test **Return to title** and **Quit**.
