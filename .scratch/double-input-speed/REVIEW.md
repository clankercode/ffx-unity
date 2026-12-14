land
reviewed head a1a1b3469

# B333 double-input-speed — Independent Review

## 1. Caller audit of `inputGetCurTime` (`0x0063_0c60`)

Verified via full PE scan of `FFX.exe` (all `E8` calls, `E9` jumps, and 32-bit literal references across all sections) and cross-checked against `upstream/ffx-rust`. There are **10 call sites across 8 functions** (plus 1 unreferenced duplicate, 0 indirect references):

| Function | Address | Call site(s) | What it uses `inputGetCurTime` for | Verdict (×1 / ×4 / ×16 / virtual clock) |
| --- | --- | --- | --- | --- |
| `Virtuos_InputManager_ctor_00630f40` | `0x0063_0f40` | `0x0063_0ff2` | Initializes `g_Virtuos_InputManager+0x88` (`last_time`) for button hold timers. | **Safe** (real time right; virtual clock untouched). |
| `InputManager_ClearHoldTimers` | `0x0063_1270` | `0x0063_12cc` | Clears the 29 button hold timers (`+8..+0x78`) and resets `+0x88`. | **Safe** (real time right; virtual clock untouched). |
| `InputManager_UpdateHoldTimers` | `0x0063_30e0` | `0x0063_30e7` | Advances the 29 button hold timers by `now - last`. Only live reader is `Virtuos_InputManager_isRepButton` (`0x0063_13a0`) -> `inputIsRepButton` (`0x0063_0d30`) -> `TOBtlGetChangePad` (`0x008a_2160`, battle party-change window Up/Down repeat). (One literal ref to `0x00ccb1e8` in `AtelDebugPage_008827b0` is dead debug code with 0 callers.) | **Safe** (real time right; virtual clock untouched). |
| `AsyncControllerTaskManager_AsyncControllerTaskManager` | `0x0068_c830` | `0x0068_c92b`, `0x0068_c933` | Initializes `+8` / `+0xc` timestamps for the 60 Hz async controller poll thread. | **Safe** (real time right; virtual clock untouched). |
| `AsyncControllerTaskManager_ThreadMain` | `0x0068_d740` | `0x0068_d77b` | Background thread polling `Input_AsyncPoll` every `0.01667 s` (60 Hz) while `g_AsyncControllerOn == 1` (Lulu's Fury Overdrive keyboard input). | **Safe after fix** (real time keeps async poll at 60 Hz instead of 60×S Hz; fixed `RealInputClock` pause freeze via `WallHoldGuard` so background reads never jump backward across pauses). |
| `AsyncControllerTaskManager_Tick` | `0x0068_dc30` | `0x0068_dc37` | Unreferenced copy of the `ThreadMain` loop body (0 refs in binary). | **Safe (dead)**. |
| `Pad_RepeatButton` | `0x0088_9980` | `0x0088_9989` | Computes `TkGetControlerReptHist` key repeat (`0.400 s` initial / `0.1667 s` repeat) via `Pad_RepeatButtons` <- `Pad_UpdateFrame` for field menus and Atel `pad_rep` (`AtelExec_Internal_871d10`). | **Safe** (real time right; virtual clock untouched). |
| `TOGetPadStatus` | `0x008b_7cd0` | `0x008b_7ce4` | Computes battle/message pad repeat (`0x025d_09d6`/`0x025d_09e6`, `0.2333 s` / `0.100 s`) for battle command menus, target select (`TOBtlGetTargetPad`), Gil input (`TOWaitBtlWinInputGil`), party change (`TOBtlGetChangePad`), and message choices. | **Safe** (real time right; virtual clock untouched). |
| `TOMenuGetPadStatus` | `0x008b_e500` | `0x008b_e50c` | Computes menu stick-to-dpad repeat (`0x025d_09e6`, `0.4667 s` / `0.1667 s`) in `TkMenuMainLoop_008a9ca0`. | **Safe** (real time right; virtual clock untouched). |

**Non-callers confirmed unaffected:** animations, cutscenes, battle ATB/CTB/Overdrive timers (`TOBtlCtrlLuluLimitWindow` uses `graphicGetTime`), Blitzball match clock, Lightning dodging, Chocobo races, Sphere Grid animations, and all virtual-clock runs (sweep, benches, `world_audit`, where `clock.is_real() == false` bypasses all hooks).

## 2. Findings and fixes

1. **`ToPadTracker::record_inactive` swallowed fresh presses starting on `g_TOPadGetCtrl == 0` ticks** (`native/ffx-unity-core/src/input_timing.rs`):
   - `record_inactive` overwrote `prev_held = chosen; prev_alt = chosen;`. If a player pressed a button during an inactive tick (`g_TOPadGetCtrl == 0`, where `TOGetPadStatus` outputs `0`), that unseen press was written into `prev`, so on the next active tick `(h ^ prev) & h == 0` swallowed the press.
   - **Fix (`a85d66834`):** Intersect (`prev_held &= chosen; prev_alt &= chosen;`) so already-active buttons stay suppressed across `ctrl == 0`, released buttons clear cleanly, and fresh presses starting during `ctrl == 0` trigger on the next active tick. Confirmed `TOGetPadStatus` at ×1 is byte-for-byte identical on active ticks and cannot leak held presses across menu close, battle end, cutscene start, Esc/bug-report menu, or B322 unfocused windows.
2. **`RealInputClock` could jump backward on background thread across pauses** (`native/ffx-unity-core/src/input_timing.rs`, `game.rs`):
   - Subtracting pause duration only on resume meant `AsyncControllerTaskManager_ThreadMain` reading during a pause saw un-discounted time followed by a backward jump on unpause.
   - **Fix (`a85d66834`, clippy clean-up `a1a1b3469`):** Freeze `RealInputClock` via `WallHoldGuard` during `wait_at_frame`, keeping `now_secs()` strictly monotonic across all threads.
3. **Sphere Grid `AbmapReadPad` (`0x00a5_7520`) used frame counters (`6` / `3`), causing 3-row jumps and 4×–8× scrolling speed** (`native/ffx-unity-core/src/input_timing.rs`):
   - `AbmapReadPad` computes `pad.repeat` (`+6`, `AbmapTryChangePlayer` L1/R1 character switch) and `pad.first` (`+8`, `AbmapPadCtrl` panel cursor/scrolling) from frame counts rather than `inputGetCurTime`. `InputSpeedSelfTest` missed this because `CommandPanel` only has 2 rows and clamps at index 1.
   - **Fix (`d6641f53a`):** Hook `AbmapReadPad` on the real clock with `AbmapRepeatTracker` (`0.200 s` initial delay, `1/30 s` `repeat`, `0.100 s` `first`), matching vanilla ×1 (`9` firsts / `25` repeats per 1.0 s hold) exactly across ×1, ×4, ×8, and ×16; virtual clock untouched.
4. **x-left `held=0` misses were a real product bug in native `Bridge` (`platform.rs`)**:
   - Under heavy CPU load (78–88% on x-left, where multi-tick `updateFFX` frames exceed 100 ms), Unity wrote `down=true` then `down=false` into `Bridge.keys` / `Bridge.pads` before the game thread called `GetDeviceState` / `XInputGetState`, silently losing real 100 ms key presses and stick flicks.
   - **Fix (`ae0b80458`):** Added a 1-poll press/release latch (`KeyLatch` and `PadSlot`, including analog stick flicks and monotonic `delivered_packet` bumps for `PadXInput_Update`), cleared immediately on `set_focus(false)` and pad disconnect.
5. **`GameInput` lifecycle leaks, B322/capture/menu/chord/withhold gate leaks, and direction-transform gaps** (`GameInput.cs`, `GameHost.cs`, `GameHost.EditorSession.cs`, EditMode tests):
   - `GameHost.EditorSession.SuspendEditorGame()` leaked the old `_input` and constructed a new `GameInput()` after `OnDestroy()` had already disposed `_input`; 6 EditMode test files also created undisposed `GameInput` instances.
   - In-flight `_subframeHoldUntil` / `_repress*` holds were not cleared when `!canSend`, allowing a player's sub-frame press to survive B322's unfocused `AutoInputHeld` gate, `ReleaseForCapture`, or `HoldAll`.
   - `SetPcCapture(false)` / `BlockHeld()` / `BlockDirectionalHeld()` did not clear same-frame event buffers, allowing a press inside a closing Esc/PC menu to leak into the game.
   - `SpeedChord` (Ctrl+Shift+Arrow) and `WithholdPending` did not clear same-frame flags on keys released before frame end, and `CollectSameFrameKeyTransitions` skipped `OwnModeDrawn` WASD, `Turn`, and `HorizontalListNav` projection.
   - **Fix (`2eaebfe44`):** Fixed all five in `GameInput` / `GameHost` / EditMode tests, tightened `CutsceneSkipAutoInputTests.PollKeepsThePlayersKeysMouseAndPadsBehindThePlayersGate`, verified 0 B/frame for `OnInputEvent + Poll` under `AllocCounter` and `Allocations.None`, and extended `InputSpeedSelfTest` with Field menu 1.0 s `HoldDown` (×1 vs ×4) and Sphere Grid `ItemsPanel` checks.
6. **Hold repeat at speed check**:
   - `TOGetPadStatus` nominal repeat is `0.100 s` (`3/30 s`) after `0.2333 s` (`7/30 s`) using strict `>`; at 30 Hz (×1), float quantization lands on 3–4 ticks (`7–8/s`), whereas at 120+ Hz (×4/×8/×16) quantization shrinks to ≤8 ms (`8–9/s`), staying completely flat across ×4/×8/×16. Field menu (`Pad_RepeatButton`, `0.400 s` / `0.1667 s`: `5/s`) and Sphere Grid (`AbmapReadPad`, `0.200 s` / `0.100 s`: `9/s`) now stay flat across ×1, ×4, ×8, and ×16.

## 3. Checks

All checks run on `a1a1b3469` after the final fix commit:

- **Native (`tools/native.sh`):**
  - `tools/native.sh clippy`: passed (0 warnings).
  - `tools/native.sh test linux`: passed — `ffx-import` 77 passed (72 lib + 1 bin + 4 integration), `ffx-state-cs` 2 passed, `ffx-unity-core` 657 unit + 20 integration passed (0 failed, 0 skipped).
  - `tools/native.sh build linux && tools/native.sh install-unity linux`: built and installed cleanly; verified symbols `inputGetCurTime (`, `TOGetPadStatus (`, `AbmapReadPad (`, `ffxu_input_trace_drain` in `libffx_unity_core.so`.
- **Unity (`tools/unity.sh`):**
  - `tools/unity.sh check`: `FFXU compile ok`.
  - `tools/unity.sh test EditMode "GameInput|BattleMenu|Focus|PauseHolds|CutsceneSkip|Input|SelfTestRetapGuard|SphereGrid|Blitz"`: **274/274 passed (0 failed, 0 skipped)** — includes 21/21 `GameInputSpeedTests` (0 B/frame `OnInputEvent + Poll` under `AllocCounter` and `Allocations.None`).
  - `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`; synced to `x-boss` and `x-left` under `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/double-input-speed-review`.
- **Live `--selftest-input-speed` on `x-boss` (`--headless --devsave=7 --battle=34,0,0 --assume-focus`):**
  - **PASS** (`ffx selftest: PASS (selftest-input-speed: 58 checks passed across speeds [1,4,8,16])`, `log-scan: ok: 0 exception/error line(s)`).
  - Key readings (`.scratch/double-input-speed/review-xboss.log`):
    - Field menu: `x4`/`x8` `kb Down hold=100ms` -> `delta=1 trg=1 rep=1`; `HoldDown 1.0s`: `x1 rep=5 (~5/s)` vs `x4 rep=5 (~5/s)`.
    - Sphere Grid: `CommandPanel` `x4`/`x8` -> `delta=1 trg=1 rep=1`; `ItemsPanel (count=3)` `x4`/`x8` -> `cursor 0->1 (delta 1, count=3)`.
    - Battle (`kb`, `pad`, `stick`, `tap`, `click` across ×1/×4/×8/×16): all `delta=1` / `depth 0->1` / `depth 1->0`, `trg=1`, `0` misses; `HoldDown 1.0s`: `x1 rep=8 (~8/s)` vs `x4 rep=9 (~9/s)`.
- **Live `--selftest-input-speed` on `x-left` (windowed, `--devsave=7 --battle=34,0,0 --assume-focus`):**
  - **PASS** (`ffx selftest: PASS (selftest-input-speed: 58 checks passed across speeds [1,4,8,16])`, `log-scan: ok: 0 exception/error line(s)`), even under heavy shared load (`box CPU busy 81% on average, 97% at most`, 3 other `FFXUnity.x86_64` processes active).
  - **0 `held=0` misses** across all 58 checks (`.scratch/double-input-speed/review-xleft.log`); Field `HoldDown 1.0s`: `x1 rep=5 (~5/s)` vs `x4 rep=5 (~5/s)`; Sphere Grid `ItemsPanel (count=3)` `x4`/`x8`: `cursor 0->1 (delta 1)`; Battle `HoldDown 1.0s`: `x1 rep=7 (~7/s)` vs `x4 rep=8 (~8/s)`.
  - *(Note: an earlier attempt during 96–98% box CPU saturation dropped Unity to 0.87–1.4 FPS / 700–1140 ms frames, stretching 100 ms coroutine holds past 400–800 ms wall time; even then, all `kb`/`pad`/`stick`/`tap` presses delivered `held >= 3`, `trg=1` with 0 `held=0` misses.)*
- **Live timing minigame — Blitzball (`--selftest-blitz --devsave=7 --blitz-warp=62,0 --blitz-probe --blitz-seconds=45 --assume-focus`):**
  - `--blitz-match-speed=1` (`x-boss --headless`): **PASS** (`ffx selftest blitz: PASS (probe: room 62 seen (bltz event True))`, `log-scan: ok: 0 exception/error line(s)`); match clock advanced strictly on game ticks (`u857..u1217`, `clock 18/300 -> 34/300`, +2 clock units per 30 updates).
  - `--blitz-match-speed=4` (`x-left` windowed): **PASS** (`ffx selftest blitz: PASS (probe: room 62 seen (bltz event True))`, `log-scan: ok: 0 exception/error line(s)`); match clock scaled with game speed (`u131..u155`: `clock 9/300 -> 13 -> 16 -> 20 -> 23/300`; `u195..u216`: `40/300 -> 44 -> 49 -> 52/300`, reaching Break/Action at `53/300` within the same 45 s window), proving Blitzball timing still follows game time and is unaffected by `inputGetCurTime`.
- **Visual/determinism sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/double-input-speed-review tools/xleft.sh --host x-left sweep 7 15 27`):**
  - **3/3 PASS exact** (`7: PASS, checkpoint matched=True, mean=9.367, 24.5 s`; `15: PASS, checkpoint matched=True, mean=6.897, 36.1 s`; `27: PASS, checkpoint matched=True, mean=6.68, 30.8 s`; `3/3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.897 / 9.367`).
- **Box cleanup:** `x-left clean --all` removed `/data/shared/ffxu-runs/double-input-speed-review` (271M); `x-boss clean --all` removed `/data/shared/ffxu-runs/double-input-speed-review` (299M).

## 4. Follow-ups

- `SaveData_PollRepeatInput_006ef320` on the native PC save overlay still uses a frame-counter repeat (unused in FFXU's UI Toolkit save/load flow).
- Under extreme CPU starvation (>233 ms for a single 2-update `TapUpdates` on a busy box), a 2-update `TapUpdates` can exceed `TOGetPadStatus`'s 233 ms repeat delay on `rep` (does not affect `trg`-driven Confirm/Back).

## 5. Owner check

try in next build: enter battle at ×4 and ×8 (e.g. `mtgz06_a` Gagazet · Mountain Cave) and navigate with keyboard, gamepad, analog stick, and mouse clicks on the battle menu — plus Field menu and Sphere Grid (including Sphere Item list and L1/R1 switching) — single presses move one row or submenu depth with no dropped or doubled presses, and holding Down repeats at the same real-time cadence as ×1.
