land
reviewed head 32ccff9dc

# Review: B375 overhead-badges

Independent review of `lane/overhead-badges` (implementer head `03c7ab85b`, merged with `ffxu-dev` at `e0540d5ea`, final reviewed head `32ccff9dc`). All six findings discovered during the review were fixed with failing-first tests and verified end-to-end on native tests, Unity EditMode, live `x-left` 16:9 + cost + sweep, and live `x-boss` 4:3 visuals.

## Findings by review item

1. **Merge with `ffxu-dev` & Lua API 20 renumbering**
   - `ffxu-dev` (`e0540d5ea`) already landed B371 `map-fog` on Lua **API 19** (`ModHost.Api19.cs`, `ModHost.cs`, `docs/modding.md`).
   - Kept B371's `ModHost.Api19.cs` and `.meta` verbatim (`git diff ffxu-dev` empty), renumbered B375 to **API 20** (`ModHost.Api20.cs` with fresh `.meta` GUID `5355d5ada09744bfa45406d7a95fcc0b`, `ModManifest.CurrentApi = 20`, bundled `capture-helper` and `ronso-hint` `api = 20`, `docs/modding.md`, and API-isolation tests verifying API ≤ 19 mods see neither `ffxu.badges` nor the new battler counter fields).
2. **Native wire & FFX memory offsets**
   - `FXBV` battler stride grew `88 -> 104` B (`+88 doom_counter`, `+89 doom_counter_init`, `+90..+102 status_counters[13]`, `+103 pad`). Checked Rust encoder (`native/ffx-unity-core/src/battle.rs`), C header (`native/include/ffx_unity_battle.h`), C# parser (`BattleModel.cs`), Rust `battle::tests` (32/32), `abi::` layout tests (77/77), and live-core `battle_view` integration test (1/1). `FXBV` stays version 6 (header byte 40 carries battler stride 104, and 88-byte records still parse cleanly) and `ffxu_abi_version` stays 3 (no C ABI signature change). Fixed one stale `BATTLER=88` doc comment in `battle.rs:2965`.
   - Verified offsets directly against read-only `upstream/ffx-rust`:
     - `upstream/ffx-rust/crates/ffx-battle/src/input.rs` (`ms_number_draw_process` / `draw_counters`, L408–464; `ms_set_death_sentence`, L743–760) and `damage.rs` (L1651–1652): confirms `+0x616 & 0x4000` (Doom bit 14), `+0x5c8` (`doom_counter`), `+0x5c9` (`doom_counter_init`), and confirms original FFX draws **bare pulsing Doom digits only** (no other counted-status badges).
     - `upstream/ffx-rust/crates/ffx-battle/src/input.rs` (`ms_check_status_before_action`, L658–680) and `status.rs` (`ms_check_status_after_action`, L488–509): confirms `+0x608..+0x614` (13 bytes matching `STATUS_COUNT_EFFECTS` at `0x00c42464`), finite counts `1..=0xfd`, `0xfe`/`0xff` permanent, and Nul* slots `6..9` non-turn-counted (`0x00`).
3. **Doom and counted statuses**
   - Remastered shows `DOOM n` (matching live counter and ticking `7 -> 6`) plus finite turn-counted statuses (`1..=253`, skipping Nul* and `0xfe`/`0xff`); Classic shows bare pulsing Doom digits only.
   - **Found & fixed:** `Battler20` in `ModHost.Api20.cs` exposed raw `doom_start` (`+0x5c9`, monster template init) even when Doom was inactive; gated `doom_start` on active Doom (`hasDoom`). Also added EditMode coverage for party-member Doom and counted statuses in both Remastered and Classic looks (`OverheadBadgeTests`).
4. **Layout & built-in badges with Lua mods off**
   - **Found & fixed (shrink overflow):** `BadgeRowLayout.LayoutRow` (`ModBadges.cs`) computed `singleRowK` using `safeGap * minK` instead of `naturalW` / `safeGap * k`, causing up to ~9.67 px right-edge overflow in the `minK <= singleRowK < 1` shrink band. Fixed with exact single-row scaling and tested across 4:3 (`1024×768`), 16:9 (`1920×1080`), 21:9 (`2560×1080`) × UI scales `1.0 / 1.5 / 2.0`.
   - **Found & fixed (selftest 1.5× scale):** `OverheadBadgesSelfTest.cs` set `UserSettings.Current.UiScale = 1.5f` without calling `Ui.Instance?.SetScale(1.5f)`, so the original `remastered-scale150.png` ran at 1.0× scale. Fixed to call `Ui.Instance?.SetScale(1.5f)` (verified `panelScale=1.200` live) and restore cleanly.
   - **Found & fixed (critical `mods-off` visual bug caught by screenshot inspection):** When Lua mods were turned off in battle (`TurnOff()` -> `_hudView.Dispose()` -> `TickBuiltInBadgesOnly()` recreating `ModHudView`), frame 0 read `_rootLayer.layout.width/height` as `float.NaN` (unlaid element). Because `NaN <= 1f` evaluates `false` in IEEE-754, `NaN` bypassed `ModHudView.Tick` and `BadgeRowLayout.LayoutRow`, permanently poisoning `_badgeAvoid[battler].Offset = (NaN, NaN)` via `Mathf.Lerp(NaN, target, motion)`. Visually, `DOOM 6` appeared at screen `(1, 3)` with no pill and no outline in both 16:9 and 4:3 `remastered-mods-off.png`. Fixed finite guards in `ModHudView.Tick` (falling back to `_rootLayer.parent.layout`, then `Screen / CurrentPanelScale`), `BadgeRowLayout.LayoutRow`, `BadgeRowLayout.PlaceRowAvoiding`, `HudAvoidance.StepOffset`, and `ModHudView.DrawBadgeRows`, plus finite-rect assertion in `OverheadBadgesSelfTest.cs`. Re-verified visually in both 16:9 and 4:3 `remastered-mods-off.png`: crisp dark octagonal `[DOOM 6]` pill directly over Ghost's head.
   - **Found & fixed (stale battle state on `mods-off` exit):** `ModRuntime.TickBuiltInBadgesOnly()` cleared built-in badges on `!battle` without clearing `_state.Battle` / `_state.Battlers`; now clears both.
5. **Smoothed head anchor**
   - Idle jitter reduction verified live (`16:9`: raw `0.336 px` mean / `0.963` p95 -> smooth `0.008 px` mean / `0.000` p95; `4:3`: raw `0.449 px` mean / `1.054` p95 -> smooth `0.002 px` mean / `0.000` p95). `ModBattler.X/Y` stays raw for mods.
   - **Found & fixed (real moves & off-screen reset):** `OverheadAnchorSmoother.StepWorld` previously held a permanent `dzXZ` lag offset during/after horizontal runs, snapped upward by `dzDown` when crossing the crown threshold, stalled ~1.4 s on downward drops, and kept stale anchors when a battler went off-screen. Added active `Moving` tracking mode (`tau = 0.06f`, settling cleanly back into rock-still idle lock within `0.35` units, instant snap if `dist > h * 2.0f`) and `ResetBattler(mb.Index)` on `!on` in `ModRuntime.Screen2`.
6. **Lua API 20 validation, bounds, isolation & cleanup**
   - **Found & fixed:** `ffxu.badges.set` previously accepted invalid IDs (spaces/control chars/overlong), silently accepted malformed colors/types, allowed `NaN`/`Infinity` for `priority`/`height`, had no per-battler cap (only 64 per mod), and did not clear badges on `ModEvent.BattleEnd` for mods lacking a `battle_end` handler. Added `ValidateBadgeId` (`1..48`, `[A-Za-z0-9_-]`), strict `ParseBadgeColor` throwing `ScriptRuntimeException`, finite checks on `priority`/`height`, type checks on `text`/`icon`, per-battler caps (`MaxBadgesPerModPerBattler = 8`, `MaxModBadgesPerBattler = 16`, leaving built-ins unblocked), and `ModBadgeRegistry.ClearAll()` on `ModEvent.BattleEnd`. Verified icon path containment inside mod folder, cross-mod isolation (`remove`/`clear`), reload, and disable.
7. **Cost & `mods alloc` p95 ~125 KB diagnosis**
   - Steady-state EditMode tests prove `0 B` allocation across 60 frames/updates for `capture-helper` + `ronso-hint` + built-in Doom sync + `BadgeRowLayout` + `OverheadAnchorSmoother`.
   - Live `x-left` 3-enemy Calm Lands cost (`1861×1024 Vulkan`, `off-2` vs `on-2`, `.scratch/overhead-badges/review-xleft.log`): `mods` mean `0.263 -> 0.286 ms` (`+0.023 ms`), `mods alloc` p95 identical to the byte (`125,296 B` vs `125,296 B`), `frame GC alloc` p95 identical (`128,752 B` vs `128,752 B`), `gpu` mean `3.681 -> 3.736 ms`.
   - **Pre-existing ~125 KB p95 `mods alloc` identified:** comes from bundled `boss-bars` (`StreamingAssets/mods/boss-bars/main.lua:1244`, untouched by B375) running its 30 Hz `ffxu.on("update")` handler (`collect_enemies()` reading `ffxu.state.enemies` through MoonSharp `ReadOnly` proxy metatables + `model.update()`). Already documented in `.scratch/boss-bars/REVIEW.md` (L71–75, ~96.5 KB p95 before B328 overkill fields) and tracked in `docs/lanes/BACKLOG.md:3389`.
8. **RED verification on `ffxu-dev`'s runtime code**
   - Reverted B375 runtime changes (`BattleModel`, `ModHudAnim`, `ModBadges`, `ModHost`, `ModHost.Api2`, `capture-helper`, `ronso-hint`) in a temporary scratch check and ran `OverheadBadgeTests|HudAnimAvoidanceTests.BundledCaptureHelper`: **10/11 failed** (every behavioral test failed; the 1 remaining allocation-only test was tightened in `e86711c06` to assert `totalPlaced == 60 * 3 * 2` so it also fails against stubs). Every review fix below had a failing-first test verified RED before its fix.

## Fixes & commits

1. **`2901fa6c0` — `lane(overhead-badges): merge ffxu-dev and renumber badge API to 20`**
   - Merged `ffxu-dev` (`e0540d5ea`), preserved B371 API 19 verbatim, moved B375 to `ModHost.Api20.cs` + `.meta`, `CurrentApi = 20`, bundled mods `api = 20`, isolation tests, and `docs/modding.md`.
2. **`4da9b7ba2` — `lane(overhead-badges): harden API 20 badge bounds, validation and battle-end cleanup`**
   - Strict ID/color/finite/type validation, per-battler caps (`8` per mod / `16` total mod badges), `ClearAll()` on `BattleEnd`, `doom_start` gated on active Doom, `!battle` cleanup in `TickBuiltInBadgesOnly`, stale comments fixed, and party-member Doom/counted-status + strict API 20 tests.
3. **`cf2219f01` — `lane(overhead-badges): fix single-row badge shrink overflow at viewport edge`**
   - Exact single-row shrink calculation in `BadgeRowLayout.LayoutRow` + 4:3 / 16:9 / 21:9 × `1.0 / 1.5 / 2.0` matrix regression test.
4. **`17e690eba` — `lane(overhead-badges): fix smoothed anchor real-move lag, jump and off-screen reset`**
   - Active `Moving` tracking mode in `OverheadAnchorSmoother.StepWorld`, `ResetBattler` on `!on` in `ModRuntime.Screen2`, and horizontal/flying regression test.
5. **`e86711c06` — `lane(overhead-badges): fix selftest 1.5x UiScale apply, add mods-off check and alloc test`**
   - Applied `Ui.Instance?.SetScale(1.5f)` in `OverheadBadgesSelfTest.cs`, added live Lua-mods-off built-in Doom verification, tightened zero-alloc layout test, and added `SteadyStateCaptureAndRonsoModsAllocateZeroBytesPerUpdate`.
6. **`32ccff9dc` — `lane(overhead-badges): guard unlaid NaN canvas size and badge avoidance offset`**
   - Finite canvas-size fallback (`_rootLayer.parent.layout` -> `Screen / CurrentPanelScale`) in `ModHudView.Tick`, finite guards in `BadgeRowLayout.LayoutRow`, `PlaceRowAvoiding`, `HudAvoidance.StepOffset`, and `ModHudView.DrawBadgeRows`, finite-rect assertion in `OverheadBadgesSelfTest.cs`, and `BadgeLayoutAndAvoidanceRejectUnlaidNaNViewportAndRecoverFromNaNPrevOffset` test.

## Checks run (on final head `32ccff9dc`)

- **Native:**
  - `tools/native.sh clippy`: **PASS** (0 warnings).
  - `tools/native.sh test battle::tests`: **32/32 PASS** (0 skipped).
  - `tools/native.sh test abi::`: **77/77 PASS**.
  - `tools/native.sh test --test battle_view`: **1/1 PASS** (0 game-gated skipped).
  - `tools/native.sh build linux` & `tools/native.sh install-unity linux`: **PASS** (no native edits after `e86711c06`, verified `libffx_unity_core.so`).
- **Unity compile & EditMode:**
  - `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
  - `tools/unity.sh test EditMode "BossBars|Modding|Badge|BattleStatus|HudAnimAvoidance|FollowPlacement|BattleInfo|Fog|Map"`: **485 passed, 0 failed, 3 skipped** (all 15 tests in `OverheadBadgeTests` PASS).
- **Live 16:9 windowed + cost on `x-left`** (`--exclusive --timeout 260`, `--devsave=82 --battle=57,0,1 --party=00060301020405ff --mods --assume-focus --selftest-overhead-badges --overhead-cost=5`, log `.scratch/overhead-badges/review-xleft.log`, pictures `.scratch/overhead-badges/review-shots/`):
  - **PASS** (exit 0, `log-scan: ok: 0 exception/error line(s)`).
  - `GPU during the run: others 0.6% on average, 1.2% at most (15:23:59 gnome-shell:1.2), over 27 samples; GPU busy 51% on average; shader clock 800-1805 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 34% at most`
  - Jitter: raw `mean 0.336px / p95 0.963 / max 2.183` -> smooth `mean 0.008px / p95 0.000 / max 0.513`.
  - Doom `7 -> 6`, `scale150 panelScale=1.200`, `[mods-off] drawn badges=1 hasBuiltInDoom=True rect=(x:691.00, y:154.00, width:46.35, height:18.33) bare=False`.
  - Cost (`1861×1024 Vulkan`):
    - `off-1` (833f, 0 badges): `mods` 0.176 ms (p95 0.680), `mods alloc` mean 18,143 B / p95 125,088, `mainWork` 4.202 ms, `render` 2.029 ms, `gpu` 3.957 ms
    - `on-1` (775f, 3 badges): `mods` 0.276 ms (p95 0.786), `mods alloc` mean 22,427 B / p95 125,680, `mainWork` 4.537 ms, `render` 1.789 ms, `gpu` 3.865 ms
    - `off-2` (882f, 1 badge): `mods` 0.263 ms (p95 0.742), `mods alloc` mean 17,935 B / p95 125,296, `mainWork` 4.084 ms, `render` 1.465 ms, `gpu` 3.681 ms
    - `on-2` (858f, 3 badges): `mods` 0.286 ms (p95 0.763), `mods alloc` mean 18,566 B / p95 125,296, `mainWork` 3.972 ms, `render` 1.550 ms, `gpu` 3.736 ms
- **Live 4:3 narrow aspect on `x-boss`** (`--headless --size 1024x768`, `--overhead-cost=0`, log `.scratch/overhead-badges/review-xboss-4x3.log`, pictures `.scratch/overhead-badges/review-shots-4x3/`):
  - **PASS** (exit 0, `log-scan: ok: 0 exception/error line(s)`).
  - Jitter: raw `mean 0.449px / p95 1.054 / max 1.150` -> smooth `mean 0.002px / p95 0.000 / max 0.189`.
  - `scale150 panelScale=1.200`, `[mods-off] drawn badges=1 hasBuiltInDoom=True rect=(x:594.00, y:335.00, width:61.81, height:24.44) bare=False`.
- **Visual inspection:** Inspected 16:9 and 4:3 `remastered-doom.png`, `classic-doom.png`, `remastered-scale150.png`, and `remastered-mods-off.png`. Every badge row sits cleanly above Ghost's bar (or Ghost's head when mods are off), zero overlaps with bars, names, CTB, command menu, or top `"Doom"` banner.
- **Regression sweep (`x-left`):** `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/overhead-badges-review tools/xleft.sh --host x-left sweep 7 15 27` -> **3/3 PASS**, 3/3 exact map/update matches, 3/3 within 12/255 (`7`: mean 9.184, `15`: mean 6.886, `27`: mean 6.681; median / worst: 6.886 / 9.184).
- **Cleanup & privacy:** Cleaned `/data/shared/ffxu-runs/overhead-badges-review` on both `x-left` (`441M`) and `x-boss` (`323M`), removed temporary `.scratch/xleft`, `.scratch/sweep`, `.build/player`, and Unity temp logs/XMLs, and verified `python3 -I tools/check-privacy.py` clean.

## Follow-ups

- None blocking landing. Pre-existing `boss-bars` 30 Hz MoonSharp proxy allocation (~125 KB p95 on 3-enemy battle) is already tracked in `docs/lanes/BACKLOG.md:3389`.
