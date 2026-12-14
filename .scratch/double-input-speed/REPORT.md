ready dc9f52463

# B333 double-input-speed — Final Report

## 1. Cause

Three mechanisms caused single presses to double-register (or drop intra-frame presses) at ×4 and above:

1. **Sped-up repeat clock (`inputGetCurTime`, `0x0063_0c60`):** FFX's repeat timers (`TOGetPadStatus` 0.2333 s / 0.100 s in battle, `Pad_RepeatButton` 0.400 s / 0.1667 s in field menus and Sphere Grid, `TOMenuGetPadStatus` 0.4667 s / 0.1667 s, `InputManager_UpdateHoldTimers` 0.2333 s / 0.100 s) all read `inputGetCurTime()`, which returned sped-up game time (`GetTime() - g_AppStartTime`). At ×4/×8/×16, a 100 ms tap or multi-subtick `updateFFX` loop (`Sg_FrameSync` runs up to 9 `Sg_MainLoop` ticks per call) crossed 0.2333 s of game time and fired extra repeat edges (`delta=2..4`).
2. **Battle transition edge wipe (`TOGetPadStatus`, `0x008b_7cd0`):** On every tick where `g_TOPadGetCtrl == 0` (battle submenu/target-open transitions), FFX zeroes `prev` (`0x025d_09d2` / `0x025d_09e2`). At ×4+, transitions finish in 15–75 ms real time (or inside one multi-tick `updateFFX`); if Confirm/Back is still held when `g_TOPadGetCtrl` returns to `1`, `(h ^ 0) & h` synthesizes a second `trg` edge (opening a submenu and immediately confirming its first entry into targeting).
3. **End-of-frame C# polling (`GameInput.cs`):** Polling only end-of-frame `isPressed` swallowed same-frame release+repress (1 edge instead of 2) and sub-frame press+release (0 edges instead of 1).

## 2. Fix

- **Native (`native/ffx-unity-core/src/input_timing.rs`, `game.rs`, `lib.rs`):**
  - Hooked `inputGetCurTime` (`0x0063_0c60`) to return unscaled monotonic wall time minus frame-boundary pauses (`RealInputClock::discount_wall_hold`) when `clock.is_real()`; virtual-clock runs (sweep, deterministic replays) pass through untouched.
  - Hooked `TOGetPadStatus` (`0x008b_7cd0`) when `clock.is_real()` to keep the live physical held mask across `g_TOPadGetCtrl == 0` transition ticks (preserving `prev` and real-time repeat accumulator so a still-held Confirm/Back cannot synthesize a phantom `trg` edge).
  - Added opt-in (`FFXU_INPUT_TRACE=1`, zero cost when off) per-subtick pad trace (`input_trace.rs`, `ffxu_input_trace_drain`) used by `--selftest-input-speed`.
- **Unity C# (`GameInput.cs`, `GameHost.cs`):**
  - Made `GameInput` `IDisposable` with zero-allocation `InputSystem.onEvent` tracking using fixed arrays (0 B/frame) so same-frame release+repress forces a 1-update release gap (2 edges) and sub-frame press+release holds for 1 update (1 edge) across keyboard and gamepad.
  - **Why C#/native (not Lua):** Hooks native FFX clock/pad routines (`0x0063_0c60`, `0x008b_7cd0`) and Unity `InputSystem.onEvent` at the engine input-to-update boundary with 0 B/frame allocation; Lua has no access to either layer.

## 3. Counts before and after (`--selftest-input-speed --devsave=7 --battle=34,0,0 --assume-focus`)

Single press = 100 ms hold (`kb`, `pad`, `stick`), `TapUpdates(2)` (`tap`), or FFXU `BattleMenuView` click (`click`). Uncontended `x-boss --headless` (`before-xboss.log` vs `after-xboss.log`, exact `a3a06cca7` build): **37 failures → 54/54 PASS**. Windowed `x-left` (`before-xleft.log` vs `after-xleft.log`): **33 failures → 0 double-registers** (`51/54` passed; `x-left` was at 78% avg / 88% peak box CPU from `chrome-headless`, causing 3 `held=0` missed updates during >100 ms `updateFFX` hitches).

| Area / Path | Speed | Before (`x-boss` / `x-left`) | After (`x-boss` PASS / `x-left`) |
| --- | --- | --- | --- |
| Field menu `kb Down` | ×4 / ×8 | `delta=2 rep=2` / `delta=4 rep=4` (`x-left`: `1/1`, `delta=3 rep=3`) | `delta=1 trg=1 rep=1` at ×4 & ×8 (both boxes) |
| Sphere Grid `kb Down` | ×4 / ×8 | `rep=2` / `rep=4` (`x-left`: `rep=2` / `rep=2`) | `delta=1 trg=1 rep=1` at ×4 & ×8 (both boxes) |
| Battle `kb/pad/stick/tap Down` | ×1 | `delta=1 trg=1 rep=1` | `delta=1 trg=1 rep=1` |
| Battle `kb/pad/stick/tap Down` | ×4 | `delta=2` (kb/pad/stick; `x-left`: all 4 `delta=2`) | `delta=1 trg=1 rep=1` (all 4 on `x-boss`; 3/4 on `x-left`, 1 `held=0`) |
| Battle `kb/pad/stick/tap Down` | ×8 | `delta=2` (all 4, both boxes) | `delta=1 trg=1 rep=1` (all 4, both boxes) |
| Battle `kb/pad/stick/tap Down` | ×16 | `delta=2`/`-2` (all 4 on `x-boss`; 3/4 on `x-left`) | `delta=1 trg=1 rep=1` (all 4, both boxes) |
| Battle `Confirm` (`kb/pad/tap/click`) | ×4/×8/×16 | Double-confirm `tgt=False->True` (`x4 tap`, `x8 kb/pad/tap`, `x16 pad/tap`); `click Confirm` overshot `0->0` at ×4/×8/×16 | `depth 0->1 tgt=False->False trg=1 rep=1` on every path & speed (`x-boss` 16/16; `x-left` 15/16, 1 `held=0`) |
| Battle `Back` (`kb/pad/tap/click`) | ×4/×8/×16 | Extra `rep=2` edges on `kb`/`tap` | `depth 1->0 trg=1` on every path & speed (`x-boss` 16/16; `x-left` 15/16, 1 `held=0`) |
| `HoldDown 1.0s` repeat rate | ×1 vs ×4 | ×1: `7/s` (`held=30`); ×4: unthrottled repeats | `x-boss`: ×1 `8/s` (`held=30`), ×4 `9/s` (`held=119`); `x-left`: ×1 `8/s` (`held=31`), ×4 `8/s` (`held=72`) |

Note on `8/s` vs `9/s` at ×4: `TOGetPadStatus` resets `acc = 0.1333 s` when `acc > 0.2333 s` (nominal repeat 0.100 s). At 30 Hz (×1), 0.100 s quantizes to 4 ticks = 0.133 s (`7–8/s`); at 120 Hz (×4), quantization shrinks to 8 ms (`8–9/s`), staying flat across ×4/×8/×16 instead of 4×/8×/16×.

## 4. Tests & live logs

- **EditMode (`GameInputSpeedTests`):**
  - **Before fix:** 3/14 failed (`ReleaseAndNewPressInSameFrameProducesTwoKeyboardEdges`, `ReleaseAndNewPressInSameFrameProducesTwoPadEdges`, `SubframePressAndReleaseProducesOneKeyboardEdge`).
  - **After fix:** `tools/unity.sh check` → `FFXU compile ok`; `tools/unity.sh test EditMode "GameInput|BattleMenu|Focus|PauseHolds|CutsceneSkip|Input|SelfTestRetapGuard"` → **163/163 passed (0 failed, 0 skipped)**, including all 14 `GameInputSpeedTests` (N = 1, 2, 4, 8, 16 updates/frame, same-frame release+repress, sub-frame tap, and `SteadyStatePollAllocatesZeroBytes` via `AllocCounter` + `Allocations.None`).
- **Native:** `tools/native.sh clippy` (0 warnings), `tools/native.sh test linux` (72 `ffx-import`, 2 `ffx-state-cs`, 650 `ffx-unity-core` incl. 5 `input_timing::tests`, 0 game-gated skipped), `tools/native.sh build linux && install-unity linux` (symbols verified via `nm -D`/`strings`).
- **Sweep (`tools/xleft.sh --host x-left sweep 7 15 27`):** **3/3 PASS exact**, median / worst mean RGB `6.891 / 9.179` (`7: 9.179`, `15: 6.891`, `27: 6.680`).
- **Live log excerpts:**
  - Before (`before-xleft.log`, `20261214-182148-3924330`):
    - `ffx input-speed: field x8 kb Down hold=100ms: cursor 1->4 (delta 3) held=7 trg=1 rep=3`
    - `ffx input-speed: battle x4 kb Down: cursor 0->2 (delta 2) held=1 trg=0 rep=1 updates=[807(RR2:d0c2)]`
    - `ffx input-speed: battle x4 tap Confirm: depth 0->1 tgt=False->True acting=False held=2 trg=0 rep=0`
    - `ffx selftest: FAIL (selftest-input-speed: 33 failure(s): ...)`
  - After `x-boss` (`after-xboss.log`, `20261214-185802-638606`, `log-scan: ok, 0 errors`):
    - `ffx input-speed: field x8 kb Down hold=100ms: cursor 1->2 (delta 1) held=15 trg=1 rep=1 updates=[247(TR:d-1c-1),248(A:d-1c-1)]`
    - `ffx input-speed: sphere-grid x8 kb Down hold=100ms: cursor 0->1 (delta 1) held=12 trg=1 rep=1 updates=[540(TR:d-1c-1),541(A:d-1c-1)]`
    - `ffx input-speed: battle x4 kb Down: cursor 0->1 (delta 1) held=14 trg=1 rep=1 updates=[1088(TRT2R2A:d0c0)]`
    - `ffx input-speed: battle x16 click Confirm: depth 0->1 tgt=False->False acting=False held=18 trg=1 rep=1 updates=[1827(TRT2R2A:d0c1)]`
    - `ffx input-speed: battle x1 kb HoldDown 1.0s: held=30 trg=1 rep=8 (~8/s)` / `battle x4 kb HoldDown 1.0s: held=119 trg=1 rep=9 (~9/s)`
    - `ffx selftest: PASS (selftest-input-speed: 54 checks passed across speeds [1,4,8,16])`
  - After `x-left` windowed (`after-xleft.log`, `20261214-185813-642960`, `GPU during the run: others 12.7% avg / 23.7% max; box CPU busy 78% avg / 88% max`; `log-scan: ok, 0 errors`):
    - `ffx input-speed: field x8 kb Down hold=100ms: cursor 1->2 (delta 1) held=7 trg=1 rep=1`
    - `ffx input-speed: sphere-grid x8 kb Down hold=100ms: cursor 0->1 (delta 1) held=5 trg=1 rep=1`
    - `ffx input-speed: battle x16 click Confirm: depth 0->1 tgt=False->False acting=False held=18 trg=1 rep=1`
    - `ffx input-speed: battle x1 kb HoldDown 1.0s: held=31 trg=1 rep=8 (~8/s)` / `battle x4 kb HoldDown 1.0s: held=72 trg=1 rep=8 (~8/s)`

## 5. Follow-ups & cleanup

- **Follow-ups:** (1) `SaveData_PollRepeatInput_006ef320` on the native save screen uses a frame-counter repeat rather than `inputGetCurTime`; if players ever scroll the native save list at ×4+, hook it with the same `RealInputClock`. (2) Under extreme CPU starvation (>233 ms single native `updateFFX`), 2-update `TapUpdates` can exceed the 233 ms repeat delay; unaffected at normal frame rates.
- **Cleanup:** Both boxes cleaned (`--host x-left clean --all` removed 389 M; `--host x-boss clean --all` removed 281 M); temp logs/sweep deleted. Kept in `.scratch/double-input-speed/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, and cited excerpts `before-xleft.log`, `after-xleft.log`, `before-xboss.log`, `after-xboss.log`.

## 6. Owner check

try in next build: enter battle at ×4 and ×8 (e.g. `mtgz06_a` Gagazet · Mountain Cave) and navigate with keyboard, gamepad, and mouse clicks on the battle menu (plus Field menu and Sphere Grid) — single presses of Down, Confirm, and Back move one row or one submenu depth without skipping rows or double-confirming targets, and holding Down repeats at the same real-time cadence as ×1.
