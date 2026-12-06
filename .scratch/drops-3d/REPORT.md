ready 9a99217a

# Lane B107 `drops-3d`: 3D Battle Spoils on the Results Screen

## 1. Survey: which battle spoils have 3D models in FFX?

Inspected `FFX_Data.vbf` (1,314 `.dae.phyre` models across `chr/`, `map/`, `btlmap/`) and `metamenu.vbf` (0 models) read-only using the repo's `ffx` CLI:

- **Weapons won — YES (41 distinct HD 3D models):** `chr/wep/w001..w065`, mapped per owner via `w_name.bin` (`+0x38 + 2 * character`, bitmask `0x4000 | n`).
- **Armour won — YES (33 distinct HD 3D models):** `chr/wep/w066..w098` (Tidus shields `w066..w070`, Yuna rings `w071..w075`, Auron bracers `w076..w079`, Kimahri armlets `w080..w084`, Wakka armguards `w085..w089`, Lulu bangles `w090..w094`, Rikku targes `w095..w098`). Verified **1,190/1,190** `(w_name × 7 characters)` pairs resolve with 0 zeroes and 0 missing models.
- **Items, Spheres, Key Items — NO per-item 3D models:** `item.bin` (112 items) has only a 1-byte `icon` (`+0x14`) indexing 16 2D icons in `menu/d3d11/icon.dds.phyre`; `important.bin` (key items) has no model ID and does not drop on battle results. `chr/obj/` holds 110 field/cutscene props (`f001` save sphere, `f002`/`f170` chests, `f010` Jecht Sphere, etc.), not battle consumables.

**Item-fallback options** (staged pictures in `.scratch/drops-3d/`, each showing real 3D Brotherhood + Crystal Shield + Solomon Ring alongside Potion / Ability Sphere / Hi-Potion):
- **Option A — Real 3D gear models only; items stay clean text** (`survey-opt-a-nothing.png`) — **Recommended (shipped now):** authentic FFX assets only, zero visual mismatch, clearest typography.
- **Option B — Real 3D gear + 2D category icons beside items** (`survey-opt-b-icons.png`) — Good optional follow-up using FFX's real `icon.dds.phyre` sprites via `item.bin +0x14`.
- **Option C — Real 3D gear + procedural FFXU 3D primitives for items** (`survey-opt-c-procedural.png`) — Not recommended: generic primitives visibly clash with real FFX HD weapon/armour geometry.

## 2. What was built

- **Native (`86661a70`, `9a99217a`):** `Importer::weapon_model(name, character)` (`native/ffx-import/src/lib.rs`), `ffxu_weapon_model(g, record)` ABI export (`native/ffx-unity-core/src/classic.rs`, `abi/classic.rs`, `native/include/ffx_unity_classic.h`, `Interop/README.md` — 179 `ffxu_*` exports), and `BattleView.spoil_models` read from `g_BtlCountsBattle` (`0x0231_0ea0`) and encoded via spare header byte 71 + trailing `u16` IDs (`battle.rs`, `ffx_unity_battle.h`) so gear models preload before the results screen opens.
- **C# model, layout, 3D stage & UI (`6821deae`, `e8334bee`, `7bb2a33a`):**
  - `Runtime/UI/Battle/SpoilsModel.cs`: `SpoilsModelResolver`, `SpoilsModelRules` (Remastered default on; Classic default off; Settings › Interface › `"3D spoils"`; `--spoils-3d=on|off`), and deterministic `SpoilsModelLayout` (places up to 6 tiles—capped by panel slack—under the Equipment won list without ever covering text or numbers; `+N` badge for overflow).
  - `Runtime/UI/Battle/SpoilsModelStage.cs`: shared 3×2 4× MSAA render-texture atlas (`B10G11R11_UFloatPack32` fallback), single `CommandBuffer` on `RenderPipelineManager.beginContextRendering` (plus resting-camera fallback when blur/dim skips the camera pass), studio lighting matching `LoadingView`/`BattlePortraits`, async `ClassicLibrary` preloading/instantiation, and full RT/material/instance teardown on close, Classic switch, toggle off, or dispose.
  - `Runtime/UI/BattleEndView.cs`, `BattleMenuView.cs`, `Resources/ffxu-battle-results.uss`, `UserSettings.cs`, `OptionsPanel.cs`, `Runtime/UI/README.md`. Gear exchange (gear full) continues working with 3D previews cleanly placed below the equipment list.
  - **Why C# instead of Lua:** requires URP `CommandBuffer`, `RenderPipelineManager.beginContextRendering`, MSAA `RenderTexture`, `ClassicLibrary` glTFast instantiation, and `ffxu_weapon_model` archive lookup—none of which belong in the sandboxed Lua UI API.
- **Independent review (`7bb2a33a`):** Fixed all 9 findings from an independent subagent review (collapsed `.br-panel` slack lock on F7/Settings/RunCost re-enable, half-rate resting-camera fallback, phantom shadows & `_ffxu_see_from` clipping at world origin, uninitialized 2 px `DontCare` gutters, 2×2 `maxWidth` cap, 7–8 drop `ExtraCount`, CLI override UX, `renderQueue` sorting + null-material guard, and tile/test hardening).

## 3. Live verification on `x-left` & `x-boss`

Developer saves used: `--devsave=79 --battle=17,0,1` (Luca Garuda: 100% Ability Sphere + Ice Brand weapon drop), `--devsave=79 --battle=24,0,5` (Mushroom Rock Road `/btlmap/kino/kino00_a`: Ability Sphere ×6 + Flametongue + 270 gil for the 60 fps opening clip), plus staged shots for the 3 survey options and gear-exchange screen (`Spoils3DSelfTest.cs`).

- **Pictures (`x-left`, Radeon RX 5700 XT Vulkan, all visually verified):**
  - Remastered 16:9 & 4:3 (1024×768) real drop: `real-drop-remastered-16x9.png` (`fit=True, clear=True, ready=1, draws=257`), `real-drop-remastered-4x3.png` (`fit=True, clear=True, ready=1, draws=282`).
  - Classic 16:9 & 4:3 (1024×768) real drop (off by default): `real-drop-classic-16x9.png`, `real-drop-classic-4x3.png` (`tiles=0, shown=False, draws=0, rt=False, inst=0`).
  - Gear exchange with 3D models: `staged-exchange-remastered.png` (Brotherhood + Crystal Shield turning below Equipment won, zero overlap).
  - Survey options: `survey-opt-a-nothing.png`, `survey-opt-b-icons.png`, `survey-opt-c-procedural.png`.
- **60 fps opening clip (`x-left`, 1× speed on `/btlmap/kino/kino00_a`):** `opening-60fps.mp4` (`443` frames, `0` skipped, encoded upright at 60 fps; visually verified).
- **Exclusive GPU cost (`x-left --exclusive`, 1861×1024, Radeon RX 5700 XT RADV NAVI10 Vulkan):**
  - `GPU during the run: others 0.6% on average, 1.0% at most (19:55:56 gnome-shell:1.0), over 23 samples; GPU busy 49% on average; shader clock 800-895 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 28% at most`
  - **OFF** (4,220 frames, `atlasDraws=0`): main-thread work `1.941 / 3.183 / 3.397 ms`, render thread `0.763 / 0.895 / 0.991 ms`, GPU `1.922 / 2.039 / 2.063 ms`, frame-gap `2.844 / 3.302 / 3.631 ms` (mean / p95 / p99).
  - **ON** (4,053 frames, `atlasDraws=4053`): main-thread work `2.015 / 3.280 / 3.511 ms`, render thread `0.834 / 0.984 / 1.104 ms`, GPU `2.006 / 2.117 / 2.143 ms`, frame-gap `2.961 / 3.418 / 3.705 ms`.
  - **Delta (mean):** main-thread work **+0.073 ms**, render thread **+0.071 ms**, GPU **+0.083 ms**, frame-gap **+0.117 ms**.
- **First-frame open time:** cold battle 1 on `x-left`: `firstOpenMs=10.85–12.31 ms` (`spoils 5.69–6.28 ms`); warm battles 2..20: `firstOpenMs=0.290–0.687 ms` (`spoils 0.155–0.480 ms`), no stall.
- **20-battle consecutive leak check (`x-boss --headless`, `--devsave=79 --battle=17,0,1 --speed=4 --drops-3d-leak=20`):** 20/20 real drops, every close `spoilRT=0, spoilInst=0`, `totalRTs 34 → 34 (delta 0)`, `alloc 226.2 → 227.9 MB (+1.7 MB)`.

## 4. Checks & leftovers

- `tools/native.sh test`: **296 passed, 0 failed** (3 ignored); `tools/native.sh build linux && tools/native.sh install-unity linux`; `nm -D` confirmed `ffxu_weapon_model` (179 `ffxu_*` symbols).
- `tools/unity.sh check`: `FFXU compile ok` (at `9a99217a`, post-merge with `ffxu-dev`).
- `tools/unity.sh test EditMode "Spoils3DTests|BattleUiTests|ResultsBackdropTests"`: **124 passed, 0 failed, 0 skipped** (`Spoils3DTests` 30/30 covering mapping, rules, and 16:9 / 21:9 / 4:3 non-overlap layout; `BattleUiTests` 71/71; `ResultsBackdropTests` 23/23).
- `python3 -I tools/check-privacy.py`: clean.
- **Kept in `.scratch/drops-3d/` (cited evidence only):** `real-drop-remastered-16x9.png`, `real-drop-remastered-4x3.png`, `real-drop-classic-16x9.png`, `real-drop-classic-4x3.png`, `staged-exchange-remastered.png`, `survey-opt-a-nothing.png`, `survey-opt-b-icons.png`, `survey-opt-c-procedural.png`, `opening-60fps.mp4`, `PROMPT.md`, `REPORT.md`. Both remote boxes cleaned (`tools/xleft.sh clean --all`, `tools/xleft.sh --host x-boss clean --all`).

## 5. Questions for the owner

1. **Classic look:** Keep 3D spoils off by default in Classic (as built), or enable them in Classic too?
2. **Items without 3D models:** Stay with **Option A** (shipped: real 3D weapon & armour models only, clean item text), add **Option B** (real 2D `icon.dds.phyre` icons beside items), or build **Option C** (FFXU procedural 3D meshes)?
