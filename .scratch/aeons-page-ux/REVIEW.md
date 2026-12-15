land with follow-ups
reviewed head d94942007

# B392 aeons-page-ux — Independent Review

## Summary

The lane's core design is sound and directly solves all five owner reports: startup background preloading removes placeholder-letter flashes on fast scroll (`0` letter frames across 20 rapid steps), `Goal.Leave` collapses dead intermediate states (`0xd -> 6 -> exit`) into one Back, Yojimbo and the Magus Sisters show a clear inline message on the Abilities tab with readable active-pill contrast in both looks, and mouse/keyboard/gamepad all reach every action.

Independent review found **five real issues** across retap guards, pre-poll input scoping, `TkMenuCtrlSummon` driver state synchronization, preload yielding/race safety, and main-thread boot frame stalls. All five were fixed in individual commits with fail-first tests, and `ffxu-dev` was merged cleanly (`7a7ffddc9`, `d94942007`).

## Findings

### 1. Merge with `ffxu-dev`
- Merged `ffxu-dev` twice (`7a7ffddc9` at `6728ecfda`, and `d94942007` at `f22e21adb`) with no conflicts; rebuilt and installed `libffx_unity_core.so` after each merge because `ffxu-dev` modified `native/ffx-unity-core`.
- The second merge brought in `ffxu-dev` commit `577671279` (`AllocationWindowsRuleTests` and `UiOrderTests` fixes on `BlitzCards` / `BlitzScorersTests` / `PartyPickerTests` / `ReserveIdleTests`), so the entire required EditMode filter now passes with 0 failures.

### 2. Game state in step (`Goal.Leave` vs `TkMenuCtrlSummon`)
- Audited `ExtraMenusDriver` against `TkMenuCtrlSummon` in `upstream/ffx-rust/crates/ffx-menu/src/tk.rs` (lines 25280–25642) and `native/ffx-unity-core/src/extra_menus.rs`.
- **Safe states:** `Goal.Leave` only taps Cancel (`0x2d`) when `s.Ready` and `s.Where` is `AeonList (0xd)`, `Status (0xf)`, or `Tabs (6)`, and immediately clears if `s.DialogPresent` or `s.Where` is `Growth`/`Stats`. In `TkMenuCtrlSummon`, Cancel from `0xf` returns to `0xd`, Cancel from `0xd` returns to `6`, and Cancel from `6` enters exit (`0x22`), never landing in a Yes/No confirm or sub-menu.
- **Bug found & fixed (`416b49f50`):**
  1. Starting Back (`Goal.Leave`/`Goal.Cancel`) or another goal did not clear queued `MaskNav` taps in `ExtraStyledPage` (and `acted` was suppressed while `Driver.Leaving || SuppressPlayerActed`), allowing a queued `ScanConfirm` from a prior action to fire into FFX mid-leave. Added `ExtraStyledPage.ClearPendingNavTaps()` and invoked it on Back/Answer/Tab/Aeon/Row transitions.
  2. `PlanLeave` cleared unconditionally on `ExtraWhere.Tabs` even when `s.Ctrl == 0xd` (permitted by `AeonWaits(Tabs, 0xd)` during transient lag), which could stop halfway at `ctrl 6` when `TabCount > 1`. Guarded `PlanLeave` (`if (s.Ctrl != 0xd || s.TabCount <= 1) Clear()`) and `PlanTab(Status)` (`if (s.Ctrl == 0xd) { Clear(); return 0; }`).
- Verified at ×1 and ×4 game speed and with fast double-press in both EditMode (`GoalLeaveAtX1AndX4WithFastDoublePressAndCtrl0xdTabsLagLeavesCleanly`) and live (`review x4 double-Back PASS: Aeons closed cleanly into Main Menu (mask=0x2)`).

### 3. Pre-poll input (`GameInput`)
- **Scoping:** `AeonsPage.SyncNav` returns immediately unless `!blocked && Open && (s.Menus.MainMask & (1u << Bit)) != 0 && _navState.Open && _navState.Slot == SlotAeons && !_navState.Tutorial && !_navState.DialogPresent`. `FieldMenuView.SyncHorizontalNav` calls `Aeons.ResetNav()` and clears `SuppressDirectionalInput` whenever Aeons is not open, and all one-shot `Withhold*` flags reset at the end of every `GameInput.Poll()`. Never leaks into other field menus, battle, or field movement.
- **Bugs found & fixed (`44aa941a1`):**
  1. **Closing-frame press eaten:** `GameInput.BlockDirectionalHeld()` gated all held directional keys/pad buttons on the frame `SuppressDirectionalInput` dropped from `true -> false`, eating a fresh directional press made on the exact frame Aeons closed through `FocusAeonCommands` back into the Main Menu. Fixed `BlockDirectionalHeld()` to exempt freshly pressed inputs (`wasPressedThisFrame` or `_eventKeySawPress` / `_eventPadSawPress`).
  2. **Own-mode WASD conflict:** `GameInput.ReadShoulderPress` (L1/R1 = `S`/`D` scancodes `0x1f`/`0x20`) did not skip WASD walk keys when `OwnModeDrawn || Turn != TurnIdentity`, so in 3rd/1st-person camera `S` hijacked Down to switch aeon and `D` triggered both tab-switch and aeon-switch on the same frame. Added zero-alloc `IsOwnModeWalkKey(Key)` and skipped shoulder switching in `AeonsPage.SyncNav` when a tab step already ran that frame.

### 4. Preload (`AeonModelCache` & `EnemyModelPreview`)
- **Bugs found & fixed:**
  1. **Yielding during room character loads & fallback race (`f74321daa`):** The implementer's cost log loaded `s002..s006` during devsave 109's room character load because `AeonModelCache.TickPreload` did not check `World.CharactersLoading != 0` or `StateView3D._loadHold.Holding`. Extracted `AeonModelCache.ShouldYield(...)` and wired `_loadHold.Holding` from `StateView3D.LateUpdate()`. Also fixed `EnemyModelPreview.TryAttachCached` to detach any in-flight fallback `_instantiateTask` (`DetachPendingInstantiate()`) so a late task cannot leave an orphaned GameObject on `_stage`.
  2. **Main-thread boot frame stall (`b5c1fa453`):** Live telemetry after Fix 4 showed a **63.24 ms** single-tick main-thread stall on `x-left` (**42.46 ms** on `x-boss`) because `AeonModelCache.BuildEntry` ran all `IdleSamples = 8` synchronous `SkinnedMeshRenderer.BakeMesh()` passes in one frame and called `asset.Instantiate` without `waitHair: false, prewarm: true`. Slicing idle framing to 1 `BakeMesh` sample per frame and passing `waitHair: false, prewarm: true` cut `x-left` `max-tick` from **63.24 ms -> 32.37 ms** (`[inst 6.22, setup 19.34, sample 7.44, finish 32.37]`, `total-main 344.2 ms`, `yielded 17`) and total background preload time from **3.68 s -> 1.66 s**.
- **Lifecycle & fallback:**
  - Verified F7 Remastered/Classic look switch + return-to-title / save reload survival live (`ready=10/10 tile=model`).
  - Verified cleanup on quit via `StateView3D.OnDestroy() -> AeonModelCache.Dispose()` (cancels tasks, destroys `_stage` and cached meshes/entries).
  - Verified `--no-aeon-preload` live on `x-boss` (`PASS aeons=10 readback=10 customize=True`, 0 exceptions); letter is shown only on missing/failed load, never while loading.
- **Resident memory acceptability:** **Acceptable.** The implementer's `+51.8 MB` delta overlapped devsave 109's room asset load; once preload yielded past character loads and completed in 1.66 s, the measured Unity allocation delta across preload was **+16.6 MB** (**+0.0 MB** managed GC heap, `0` per-frame CPU/GPU work when inactive, freed on quit). Even at the +51.8 MB upper bound (~5.2 MB per aeon), keeping all 10 aeon models resident is well within desktop budgets and directly satisfies the owner's request ("always have them loaded from when the game first starts up").

### 5. Self-test guard
- **Bug found & fixed (`b67a05297`):** `SelfTestRetapGuardTests.EveryTimedRetapInSelfTestsUsesSharedIdleGuard` failed on `AeonPagesSelfTest.cs:210` because the fast-scroll loop called `host.TapUpdates(DownScan)` directly. Replaced with `SelfTestInput.TapIfIdle(host, DownScan)`.

### 6. Device parity walk (pad-only, keyboard-only, mouse-only)
Walked every row of the report's parity table via `--selftest-aeon-pages --aeons-review-parity` on devsave 109 (both 16:9 GPU `1861x1024` on `x-left` and 21:9 headless `2560x1080` on `x-boss`):
- **Mouse-only:** Tab clicks (`Status`, `Abilities`, `Attributes`, refused `Abilities` on Yojimbo & Cindy), roster click, `‹`/`›` aeon switcher inside `Abilities` and `Attributes`, taught `Dark Attack` on Valefor, raised HP on Ifrit (`3067 -> 3167`), 1-Back click leaves from roster -> **PASS**.
- **Keyboard-only:** `Left`/`Right` tab switching from every view, `Up`/`Down` roster navigation, `S`/`D` aeon switching inside `Abilities` and `Attributes`, taught `Sleep Attack`, raised HP (`3167 -> 3267`), 1-Back (`X`) leaves from roster -> **PASS**.
- **Gamepad-only:** D-pad/stick `Left`/`Right` tabs, `Up`/`Down` roster, `L1`/`R1` aeon switching inside `Abilities` and `Attributes`, taught `Sleep Buster`, raised HP (`3267 -> 3367`), 1-Back (East) leaves from roster -> **PASS**.
- **Yojimbo & Magus Sisters (Cindy/Mindy):** Refused Abilities shows `"Yojimbo can't learn abilities."` / `"Cindy can't learn abilities."` with readable active tab pill in both Remastered and Classic and clean 1-Back to roster; verified at both 16:9 and 21:9.

### 7. Pictures inspected and captured
- **Lane's 9 shots inspected (`.scratch/aeons-page-ux/shots/`):**
  - `aeons-remastered.png` / `aeons-classic.png`: Valefor 3D model cleanly framed, `‹`/`›` buttons on left card, `Status` tab active, 10-aeon roster, truthful footer (`▲ ▼ or S/D aeon · ◄ ► tab · Back leaves`) in both looks.
  - `yojimbo-abilities-remastered.png` / `yojimbo-abilities-classic.png`: Yojimbo 3D model, `Abilities` tab active with legible dark ink on teal (Remastered) and dark navy on yellow (Classic), centered `"Yojimbo can't learn abilities."`, footer `"◄ ► tab · S/D aeon · Back to roster"`.
  - `attributes-remastered.png` / `attributes-classic.png`: Mindy 3D model with `‹`/`›` buttons, `Attributes` tab active, 10 stat rows + cost card.
  - `abilities-remastered.png` / `abilities-classic.png`: Valefor 3D model, `Abilities` tab active, 61-row list (`1–10 / 61`) + cost card.
  - `aeon-04-bahamut.png`: Bahamut 3D model with rigid back wheel properly attached.
- **Review shots captured & inspected (`.scratch/aeons-page-ux/review-shots-16x9/` [6 PNGs, `x-left` GPU 1861x1024] & `.scratch/aeons-page-ux/review-shots-21x9/` [10 PNGs, `x-boss` 2560x1080]):**
  - `review-shots-16x9/magus-cindy-abilities-{remastered,classic}.png` & `review-shots-21x9/magus-cindy-abilities-{remastered,classic}.png`: Cindy 3D model framed cleanly, `Abilities` tab active with high-contrast pill in both looks, `"Cindy can't learn abilities."` centered, `Special Attack: Camisade / Overdrive: Delta Attack`, footer `"◄ ► tab · LB/RB aeon · Back to roster"`.
  - `review-shots-16x9/magus-mindy-status-{remastered,classic}.png` & `review-shots-21x9/magus-mindy-status-{remastered,classic}.png`: Mindy 3D model, `Status` tab active, `Abilities` tab subtly muted, Mindy highlighted in 10-aeon roster, clean 16:9 and 21:9 centering.
  - `review-shots-16x9/yojimbo-abilities-{remastered,classic}.png` & `review-shots-21x9/yojimbo-abilities-{remastered,classic}.png`: Yojimbo model, `Daigoro · Kozuka · Wakizashi · Zanmato`, `"Yojimbo can't learn abilities."`, clean layout across both looks and aspect ratios.
  - `review-shots-21x9/{aeons-remastered,aeons-classic,abilities-remastered,attributes-remastered}.png`: Verified panel stays centered with balanced ultrawide margins, no clipping or stretched tiles on 21:9.

## Fixes Committed

| Commit | Summary | Fail-first test(s) |
|---|---|---|
| `7a7ffddc9` | Merge `ffxu-dev` (`6728ecfda`) into `lane/aeons-page-ux` | — |
| `b67a05297` | `lane(aeons-page-ux): use TapIfIdle in fast-scroll loop` | `SelfTestRetapGuardTests.EveryTimedRetapInSelfTestsUsesSharedIdleGuard` |
| `44aa941a1` | `lane(aeons-page-ux): preserve closing-frame presses and WASD in own-mode` | `GameInputSpeedTests.ClosingSuppressDirectionalInputDoesNotEatFreshDirectionPress`, `GameInputSpeedTests.OwnModeWalkKeysDoNotTriggerShoulderPress` |
| `416b49f50` | `lane(aeons-page-ux): clear pending nav taps on Back and guard ctrl 0xd lag` | `AeonsPageTests.GoalLeaveAtX1AndX4WithFastDoublePressAndCtrl0xdTabsLagLeavesCleanly`, `AeonsPageTests.BackClearsPendingNavTapsBeforeStartingLeave` |
| `f74321daa` | `lane(aeons-page-ux): yield aeon preload on character loads and detach fallback race` | `AeonsPageTests.AeonPreloadYieldsDuringCharacterLoadsAndLoadHold`, `AeonsPageTests.TryAttachCachedCleansUpPendingFallbackInstantiate` |
| `27dc4bf6f` | `lane(aeons-page-ux): add review parity mode to AeonPagesSelfTest` | Live parity coverage (teach ability + raise stat per device, Cindy, x4 double-Back, F7+reload) |
| `b5c1fa453` | `lane(aeons-page-ux): slice aeon preload idle framing across frames` | `AeonsPageTests.AeonPreloadSlicesIdleFramingAcrossMultipleFrames` |
| `d94942007` | Merge `ffxu-dev` (`f22e21adb`) into `lane/aeons-page-ux` | — |

## Checks

- `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (installed at `d94942007`).
- `tools/unity.sh check`: **PASS** (`FFXU compile ok` at `d94942007`).
- `tools/unity.sh test EditMode "AeonsPage|FieldMenu|MenuModel|Aeon|ExtraMenus|GameInput|MirroredModelCull|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: **PASS** (**211/211 passed, 0 failed, 0 skipped** at `d94942007`).
- Live `x-left` GPU 16:9 (`1861x1024`, devsave 109, `--selftest-aeon-pages --aeons-review-parity`, `b5c1fa453`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/aeons-page-ux-review`): **PASS** (`aeons=10 readback=10 customize=True`, `ready=10/10 failed=0 in 1.66s`, `alloc=+16.6MB`, `max-tick=32.37ms [inst 6.22 setup 19.34 sample 7.44 finish 32.37]`, `total-main=344.2ms`, `yielded=17`, `fast-scroll: steps=20/20 frames=150 letter-frames=0 loading-frames=0`, all mouse/keyboard/gamepad teach+stat parity, x4 double-Back, F7+reload survival PASS, `log-scan: 0 exceptions`).
- Live `x-boss` headless 21:9 (`2560x1080`, devsave 109, `--selftest-aeon-pages --aeons-review-parity`, `27dc4bf6f`): **PASS** (`aeons=10 readback=10 customize=True`, 0 exceptions).
- Live `x-boss` headless `--no-aeon-preload` (`1280x720`, devsave 109, `27dc4bf6f`): **PASS** (`aeons=10 readback=10 customize=True`, 0 exceptions).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/aeons-page-ux-review tools/xleft.sh --host x-left sweep 7 15 27` (at `d94942007`): **PASS** (`3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; mean RGB 9.225 / 6.893 / 6.681; median / worst 6.893 / 9.225`).
- `python3 -I tools/check-privacy.py`: **PASS** (`privacy: clean`).

## Follow-ups

1. **Further reduce remaining boot preload peak tick (`finish 32.37 ms`, `setup 19.34 ms` -> < 16 ms):** Slicing `BakeMesh` cut `max-tick` in half (63.24 ms -> 32.37 ms, `sample` 7.44 ms), but `FinishIdleFrames` still runs `FitView` twice synchronously over all 8 samples' vertices on one frame (~32 ms in Mono on high-poly aeons) and `CreateEntryBase` runs `StagePivot` + `MirrorCull.Sync` in one frame (~19 ms). Splitting `SquareFrame` and `RoundFrame` across separate ticks (or running pure-math `FitView` on a worker thread) and spreading `SkinMirrorCull` initial inspection would keep every boot tick comfortably under a 16 ms 60 Hz frame budget. Note also that `asset.Instantiate`'s async continuations run on Unity's main-thread `SynchronizationContext` outside `TickPreload`, so `_maxInstMs` (6.22 ms) only measures kicking off the task, not glTFast's internal instantiation slices.
