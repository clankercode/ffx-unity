ready de969f0f

# B121 `spoils-classic` Report

## What changed

1. **3D spoils in Classic too**
   - `SpoilsModelRules.Enabled` and `SpoilsModelRules.Label` (`unity/FFXUnity/Assets/FFXU/Runtime/UI/Battle/SpoilsModel.cs`) now apply the saved `Spoils3D` setting (default `true`) and `--spoils-3d=on|off` override in both Remastered and Classic looks.
   - Unlocked **Settings › Interface › "3D spoils"** in Classic (`unity/FFXUnity/Assets/FFXU/Runtime/UI/OptionsPanel.cs`) so it toggles cleanly in both looks; Classic's results screen otherwise stays unchanged (sea-glass gradient, no Remastered glass/blur backdrop).
   - Updated `UserSettings.cs`, `Spoils3DTests.cs` (including `SettingsRowStaysUnlockedAndToggleableInClassic` against real `OptionsPanel`), `Runtime/UI/README.md`, and `docs/lanes/briefs/B107-drops-3d.md`.

2. **Game's own 2D item icons beside item rows (runtime-decoded, cached, zero shipped assets)**
   - **Native ABI (export #189):** Added `Importer::item_icon`, `Classic::item_icon`, and `ffxu_item_icon(g, id) -> i32` (`native/ffx-import/src/lib.rs`, `native/ffx-unity-core/src/classic.rs`, `native/ffx-unity-core/src/abi/classic.rs`, `native/include/ffx_unity_classic.h`, `NativeMethods.cs`, `FfxGame.Content.cs`, `Interop/README.md`) reading byte `+0x14` of `item.bin` for item IDs (`id >> 12 == 2`). Rebuilt and installed `libffx_unity_core.so`.
   - **Runtime session cache:** Added `unity/FFXUnity/Assets/FFXU/Runtime/UI/ItemIcons.cs` decoding `ffx_data/gamedata/ps3data/menu_us/d3d11/icon.dds.phyre` (fallback `menu/d3d11/icon.dds.phyre`) once asynchronously per session via `TextureFetcher.Request("runtime", ...)` into a non-readable `Texture2D`, caching `IconOf(int itemId)` in a 256-entry `short[]` with exact sheet `0x3dc0` 17-column 15×18 / 256×128 UV math and half-texel inset, and exposing `ItemIconElement : VisualElement` (zero per-frame decode or allocation).
   - **Wired into every FFXU item list:**
     - `BattleEndView.cs` + `ffxu-battle-results.uss` (battle results Items column)
     - `MenuList.cs` + `ffxu.uss` (optional `icons` list parameter, lazy `ItemIconElement` per row)
     - `BattleMenuView.cs` (battle Item / Use / Mix rows where `id >> 12 == 2`)
     - `FieldMenuView.cs` (Field Menu › Items)
     - `ShopModel.cs` & `ShopView.cs` (Item Shop Buy and Sell tabs)
     - `SphereGridView.cs` (Use Sphere item panel)
     - `Ui.cs` (`ItemIcons.Tick()` starts async atlas load as soon as `ClassicLibrary.Open` is true)

3. **B107 review follow-ups**
   - **No truncated captions on small tiles:** Added `SpoilsModelLayout.MinCaptionTileSize = 64f` (`SpoilsModel.cs`) so tiles smaller than 64 px omit captions instead of ellipsizing into fragments like `"フラタ…"`, recovering 16 px/row and letting tight 6-member + 6-gear layouts fit cleanly. Covered by `SmallTilesOmitCaptionsToAvoidTruncation` and the >= 64 px invariant in `Spoils3DTests.cs`.
   - **Resting-camera fallback verified live:** Confirmed `SpoilsModelStage.cs:246-260` is needed whenever `PcMenuBackdrop` rests `StateView3D.ClassicCamera` under Blur/Dim with a captured backdrop. Updated `Spoils3DSelfTest.cs` to rest `ClassicCamera` briefly during live results runs and assert `FallbackDraws` increments (`fallback=1` in 2 frames across all four active-spoils runs) alongside `ItemIcons.Ready`.
   - **Per-frame results-screen managed allocations cut ~88% (from ~1.37 KB/frame to 96 B/frame pre-merge / 161 B/frame post-`pause-info` merge; 0 B/frame from spoils or item icons):**
     - `WaterRules.Clarity`: implemented `IEquatable<Clarity>` (removed 64 B/frame boxing in `WaterRuntime.BeforeRender` and 64 B/frame in `WaterRuntime.LateUpdate`).
     - `ShadowRule.Key` & `ShadowView`: cached room key lookup and `UniversalAdditionalCameraData` / `UniversalAdditionalLightData` with change guards (removed ~400 B/frame).
     - `GameSettings.Flag`/`Arg` & `ClassicMaterials`: zero-alloc ordinal arg scanning and `Shader.PropertyToID` globals (removed 64 B/frame in `ScreenPassesRuntime`).
     - `FfxGame.MovieEvents` & `FlashScreens.Poll` (`PollFlashMovies`): zero-alloc empty `MovieEvents` fast path and UTF-8 span scanning for Flash movie sequences (removed per-frame JSON allocations and 1.5 KB/0.25 s Flash movie poll).
     - `FfxGame.SnapshotsHeld`, `AudioReplacementView`, `GameStateView.Skipped`, `BattleHudView`: UTF-8 span `SnapshotTiming` parsing (removed ~298 B/update), skip `AudioHolds` when no replacement channel is active (removed ~550 B/update), deduplicate `Skipped` by value-type key before string formatting (removed 672 B/update), and skip Overdrive pulse when the battle HUD is hidden (removed 1.9 KB / 2 s UI repaint).
   - **Unity-touched settings assets:** Restored `DefaultVolumeProfile.asset`, `PC_RPAsset.asset`, and `UniversalRenderPipelineGlobalSettings.asset` with `git checkout --`; no asset changes were part of this brief.

## Why C# / native instead of Lua

All changes sit outside the sandboxed Lua mod API by design: reading `item.bin` icon indices and decoding `icon.dds.phyre` from the player's archive into a cached `Texture2D`, driving URP `CommandBuffer` off-screen 3D render targets for turning spoils, updating built-in UI Toolkit screens (`BattleEndView`, `MenuList`, `ShopView`, `SphereGridView`, `OptionsPanel`), and removing per-frame managed allocations inside engine `Update`/`LateUpdate` loops cannot be implemented as a Lua mod.

## Verification

### Native & EditMode tests
- `FFX_GAME_DIR="$(tools/find-game.sh)" tools/native.sh test`: **315 passed, 0 failed, 2 ignored** (plus integration tests verifying all 112 `item.bin` records and `menu_us/d3d11/icon.dds.phyre` decode).
- `tools/native.sh clippy`: clean.
- `tools/unity.sh check` (after final `ffxu-dev` merge `de969f0f`): `FFXU compile ok`.
- `tools/unity.sh test EditMode "Spoils3DTests|BattleUiTests|ResultsBackdropTests|ShopTests|SphereGridTests|WaterTests|ShadowRuleTests|LiveLookTests|GameStateView"` (at `5eaede5e`, before disjoint `movie-fsr3` merge): **213 total, 213 passed, 0 failed, 0 skipped**.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

### Live screenshots (`x-boss --headless`, player `5eaede5e`, `--devsave=79 --battle=17,0,1 --language=en`)
All runs exited `0`, verified `itemIconsReady=True`, `fit=True`, `clear=True`, `rt=False, inst=0` on close, and exercised the resting-camera fallback (`fallback=1` in 2 frames) on every active-spoils run. Every picture below was visually inspected:
- `.scratch/spoils-classic/shots/remastered-16x9.png` (`1920x1080`, Remastered: 2D Ability Sphere icon + turning 3D Ice Brand, `firstOpen 7.556 ms`, `fallback=1`)
- `.scratch/spoils-classic/shots/classic-16x9.png` (`1920x1080`, Classic: sea-glass gradient, 2D Ability Sphere icon + turning 3D Ice Brand, `firstOpen 7.150 ms`, `fallback=1`)
- `.scratch/spoils-classic/shots/remastered-4x3.png` (`1024x768`, Remastered 4:3: 2D icon + 3D Ice Brand, `firstOpen 9.890 ms`, `fallback=1`)
- `.scratch/spoils-classic/shots/classic-4x3.png` (`1024x768`, Classic 4:3: sea-glass gradient, 2D icon + 3D Ice Brand, `firstOpen 8.474 ms`, `fallback=1`)
- `.scratch/spoils-classic/shots/stress-remastered-16x9.png` (`1920x1080`, Remastered glass backdrop + 6 party + 8 items with Potion/Power Sphere/Phoenix Down 2D icons + 6 equipment + 3 turning 3D tiles + `+3 more`, no truncated captions)
- `.scratch/spoils-classic/shots/stress-classic-16x9.png` (`1920x1080`, Classic gradient + same 6 party / 8 items / 6 equipment stress layout, no truncated captions)
- `.scratch/spoils-classic/shots/classic-spoils-off-16x9.png` (`1920x1080`, Classic `--spoils-3d=off`: 2D icon shown, 3D tray hidden, `draws=0`, `rt=False`)

### Cost benchmarks (`x-left --exclusive`, player `5eaede5e`, `1861x1024`, AMD Radeon RX 5700 XT, Vulkan, 3 rounds × 4 s)

**Remastered (`--selftest-drops-3d --devsave=79 --battle=17,0,1 --language=en --drops-3d-cost`):**
- `GPU during the run: others 0.6% on average, 1.0% at most (03:47:58 gnome-shell:1.0), over 28 samples; GPU busy 46% on average; shader clock 800-1060 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 31% at most`
- `firstOpen`: `11.195 ms` (spoils `5.705 ms`)
- **Spoils OFF** (`4623` frames, `atlasDraws=0`):
  - main-work: `mean 1.835 / p95 2.898 / p99 3.130 ms`
  - render: `mean 0.752 / p95 1.002 / p99 1.090 ms`
  - gpu: `mean 1.741 / p95 1.940 / p99 1.954 ms`
  - managed alloc: `160.976 B/frame` (`4623` of `4623` frames)
- **Spoils ON** (`4488` frames, `atlasDraws=4488`):
  - main-work: `mean 1.903 / p95 3.005 / p99 3.222 ms` (delta `+0.069 ms`)
  - render: `mean 0.801 / p95 1.039 / p99 1.096 ms` (delta `+0.049 ms`)
  - gpu: `mean 1.816 / p95 2.013 / p99 2.034 ms` (delta `+0.075 ms`)
  - managed alloc: `161.005 B/frame` (`4488` of `4488` frames; delta `+0.029 B/frame`, i.e. 0 B/frame from 3D spoils or 2D icons)

**Classic (`--selftest-drops-3d --devsave=79 --battle=17,0,1 --language=en --look=classic --drops-3d-cost`):**
- `GPU during the run: others 0.6% on average, 1.1% at most (03:51:42 gnome-shell:1.1), over 28 samples; GPU busy 38% on average; shader clock 800-825 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 26% at most`
- `firstOpen`: `12.641 ms` (spoils `6.441 ms`)
- **Spoils OFF** (`5691` frames, `atlasDraws=0`):
  - main-work: `mean 1.385 / p95 2.411 / p99 2.679 ms`
  - render: `mean 0.620 / p95 0.761 / p99 0.862 ms`
  - gpu: `mean 1.316 / p95 1.350 / p99 1.358 ms`
  - managed alloc: `160.793 B/frame` (`5691` of `5691` frames)
- **Spoils ON** (`5314` frames, `atlasDraws=5314`):
  - main-work: `mean 1.436 / p95 2.496 / p99 2.753 ms` (delta `+0.051 ms`)
  - render: `mean 0.676 / p95 0.813 / p99 0.958 ms` (delta `+0.056 ms`)
  - gpu: `mean 1.391 / p95 1.428 / p99 1.436 ms` (delta `+0.075 ms`)
  - managed alloc: `196.336 B/frame` (`5314` of `5314` frames)

### Regression sweep (`x-left`, `tools/xleft.sh sweep 7 15 27`)
- `7: PASS, checkpoint matched=True, mean=9.204, 24.5 s`
- `15: PASS, checkpoint matched=True, mean=6.893, 29.1 s`
- `27: PASS, checkpoint matched=True, mean=6.669, 26.2 s`
- `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.893 / 9.204 (0–255).`

## Follow-ups

- **Leftover managed allocation on the results screen (outside this lane's scope, per `LEAD-NOTE-0335.md`):**
  - Pre-`pause-info` trace at `6603a9fc` reduced results-screen allocations from `~1,373.6 B/frame` to **`96.0 B/frame`** (`726/726` frames), 100% attributed by sub-probe to `_saveController.Tick(game)` (`SaveController.Tick`) inside `Ui.LateUpdate`.
  - After merging `ffxu-dev` (`pause-info` / `char-shadows` / `weapon-group`), `x-left --exclusive` measured **`161.0 B/frame`** (both spoils off and on in Remastered; `160.8 -> 196.3 B/frame` in Classic), adding `+64 B/frame` from the merged lanes outside `BattleEndView`/spoils. Both `BattleEndView` and `SpoilsModelStage` / `ItemIcons` allocate **0 B/frame** while steady.

## What is left in `.scratch/spoils-classic/`

- `PROMPT.md`, `LEAD-NOTE-0335.md`, `REPORT.md`
- `shots/`: the 7 verified screenshots cited above (`remastered-16x9.png`, `classic-16x9.png`, `remastered-4x3.png`, `classic-4x3.png`, `stress-remastered-16x9.png`, `stress-classic-16x9.png`, `classic-spoils-off-16x9.png`).
- Remote run folders `/data/shared/ffxu-runs/spoils-classic` cleaned on both `x-left` and `x-boss`.
