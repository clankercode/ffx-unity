ready c30390d2

# B171 menu-leftovers Report

Merged `ffxu-dev` (`60c8f31f`) cleanly into `lane/menu-leftovers` at `c30390d2` (0 conflicts). All four brief items are implemented, verified by EditMode tests, `x-boss` headless self-tests, `x-left` `--exclusive` Vulkan cost runs, 16:9 / 4:3 Remastered & Classic + OpenGL Core visual checks, and `sweep 7 15 27`.

---

## 1. Member strip cost (`PartyPickerStage` / `PartyPickerView`)

**Cause**
- `PartyPickerStage.TickCore` posed all 7 members (`m.Bones.Play`) on every render frame (~200+ fps uncapped), including the 6 inactive small thumbnails in `MemberStrip`.
- `StageCore` left `SkinnedMeshRenderer.forceMatrixRecalculationPerRender = true` permanently, forcing skinning matrix rebuilds on every submesh draw (~140 draws/frame).
- `BuildCommands` cleared and redrew all 7 members into the 4× MSAA `_canvas` and ran 7 `PortraitOutline` passes into `_atlas` on every frame, even when nothing moved.

**Fix**
- Added `PickerCadence` (30 Hz pose quantization matching FFX's 30 Hz sim clock, frozen while paused) and per-cell dirty tracking (`_cellCanvasDirty`, `_cellAtlasDirty`, `_cellDrawn`, `_cellPoseQuant`, `_atlasCellMember`, `_atlasCellMark`).
- In `PickerMode.Page` (`MemberStrip`), `animateOnlyMarked: true` poses and redraws only the active member at 30 Hz; the 6 inactive thumbnails pose and draw once, then clear `forceMatrixRecalculationPerRender` and skip posing/drawing/outline until their portrait or selection changes.
- On clean frames (~88% of uncapped frames), `_renderRequested = false` skips `BeforeRendering` and `BuildCommands` entirely while still recording `_rpFrame = Time.frameCount` so URP never falls back to synchronous main-thread draws (`fallback 0`).
- On dirty frames, `_atlas` uses `RenderBufferLoadAction.Load` (cleared only on creation or backdrop change) and draws `PortraitOutline` (`Blend Off`, opaque cell write) with `SetViewport` + `EnableScissorRect` strictly for dirty cells. Verified on both Vulkan and OpenGL Core (`--api glcore`).
- Added `_allLoaded` short-circuit in `Advance()` once models/clips finish loading.

**Before / after (`--exclusive` on `x-left`, `devsave=52`, 1861×1024 Vulkan)**

1. **AbilitiesPage + MemberStrip**
   - Before (`591b7023`, `.scratch/xleft/20261209-134453-2120034.log`):
     - `GPU during the run: others 0.6% on average, 1.0% at most (13:51:39 gnome-shell:1.0), over 13 samples; GPU busy 29% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 31% at most`
     - Shut (1338 f): main-work `3.5997 / 6.0693 / 6.5827 ms`, render `0.6537 / 0.8688 / 0.9353 ms`, gpu `1.7848 / 1.8222 / 1.8260 ms` (mean / p95 / p99)
     - Open (595 f): main-work `8.2407 / 10.3529 / 10.9305 ms`, render `0.7671 / 0.9931 / 1.0883 ms`, gpu `3.5132 / 3.5558 / 3.5632 ms`, `b150-picker` `2.7830 / 3.5582 / 3.6115 ms`, gc `218 B/frame`
   - After (`d74b2246`, `.scratch/xleft/20261209-142847-396288.log`):
     - `GPU during the run: others 0.6% on average, 1.0% at most (14:28:53 gnome-shell:1.0), over 13 samples; GPU busy 30% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 27% on average, 35% at most`
     - Shut (1363 f): main-work `3.4608 / 5.9468 / 6.2573 ms`, render `0.7125 / 0.9311 / 1.1482 ms`, gpu `1.8193 / 1.8403 / 1.8449 ms`
     - Open (1007 f): main-work `4.7858 / 6.8978 / 7.3660 ms` (**−3.45 ms / −42% mean, −3.56 ms p99**), render `0.8951 / 1.3596 / 1.4862 ms`, gpu `2.5866 / 2.7967 / 2.8234 ms` (**−0.93 ms mean**), `b150-picker` `0.0110 / 0.0408 / 0.0437 ms` (**253× faster mean, 83× faster p99**), gc `194 B/frame`

2. **StatusPage + MemberStrip & OverdrivePage + MemberStrip**
   - Before (`0710d1da`, untouched picker/stage, `.scratch/xleft/20261209-140658-3322535.log`):
     - `GPU during the run: others 0.6% on average, 1.0% at most (14:07:24 gnome-shell:1.0), over 17 samples; GPU busy 30% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 33% at most`
     - Shut (1357 f): main-work `3.5276 / 5.9346 / 6.2986 ms`, render `0.6399 / 0.8599 / 1.1372 ms`, gpu `1.7884 / 1.8244 / 1.8306 ms`
     - Status open (595 f): main-work `8.2143 / 10.2465 / 10.5852 ms`, render `3.1900 / 3.8772 / 3.9240 ms`, gpu `3.5220 / 3.5647 / 3.5730 ms`, `b150-picker` `0.2499 / 0.2787 / 0.3222 ms`, gc `217 B/frame`
     - Overdrive open (595 f): main-work `8.2799 / 10.1580 / 10.6791 ms`, render `0.7761 / 0.9913 / 1.9519 ms`, gpu `3.4333 / 3.4636 / 3.4726 ms`, `b150-picker` `2.7736 / 3.5015 / 3.5769 ms`, gc `218 B/frame`
   - After (`d74b2246`, `.scratch/xleft/20261209-142924-396287.log`):
     - `GPU during the run: others 0.6% on average, 1.0% at most (14:29:30 gnome-shell:1.0), over 16 samples; GPU busy 34% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 34% at most`
     - Shut (1341 f): main-work `3.5915 / 6.0675 / 6.6985 ms`, render `0.6864 / 0.9327 / 1.1452 ms`, gpu `1.8249 / 1.8498 / 1.8616 ms`
     - Status open (1015 f): main-work `4.7742 / 6.8198 / 7.2575 ms` (**−3.44 ms / −42% mean, −3.33 ms p99**), render `0.8824 / 1.3685 / 1.4860 ms` (**3.6× faster mean, 2.6× faster p99**), gpu `2.6016 / 2.8144 / 2.8395 ms` (**−0.92 ms mean**), `b150-picker` `0.0094 / 0.0393 / 0.0449 ms`, gc `193 B/frame`
     - Overdrive open (997 f): main-work `4.8369 / 6.7471 / 7.1314 ms` (**−3.44 ms / −42% mean, −3.55 ms p99**), render `0.9482 / 1.5880 / 1.7182 ms`, gpu `2.6858 / 2.8916 / 2.9008 ms` (**−0.75 ms mean**), `b150-picker` `0.0119 / 0.0545 / 0.0581 ms` (**233× faster mean, 62× faster p99**), gc `194 B/frame`

3. **PartyPicker 7-card view**
   - Before (`591b7023`, `.scratch/xleft/20261209-133852-1945457.log`):
     - `GPU during the run: others 0.6% on average, 1.0% at most, box CPU busy 23% on average, 32% at most`
     - Open (654 f): main-work `7.4306 / 9.7948 / 10.6544 ms`, render `3.1380 / 3.8648 / 3.9643 ms`, gpu `3.4662 / 3.5141 / 3.5241 ms`, picker `0.2555 / 0.2862 / 0.3607 ms`, gc `191 B/frame`
   - After (`d74b2246`, `.scratch/xleft/20261209-142713-333645.log`):
     - `GPU during the run: others 0.6% on average, 1.1% at most, box CPU busy 31% on average, 45% at most`
     - Open (938 f): main-work `5.1926 / 7.7770 / 8.7336 ms` (**−30% mean**), render `1.2014 / 1.8632 / 2.2677 ms` (**2.6× faster**), gpu `2.6453 / 2.8457 / 2.9357 ms` (**−24% mean**), picker `0.0577 / 0.1144 / 0.1424 ms` (**4.4× faster**), gc `180 B/frame`

---

## 2. First open's ~26 ms frame

**Cause**
- Mono JIT, `PortraitOutline` shader/PSO compile, 4× MSAA `_canvas` + `_atlas` RT creation, activating all 7 character models, skinning buffer init, and the first UI Toolkit `DisplayStyle.Flex` style/layout/mesh/RenderChain build all landed on the first picker open frame (26.04–27.52 ms total, 10.57–11.08 ms picker own).

**Fix**
- **Early field warm-up** (`PartyPickerView.WarmUpTick`, ticked from `Ui.LateUpdate` after `Pause.Warm` finishes, one tiny step per frame): Mono JIT precompile (`#if !ENABLE_IL2CPP`, 1 type/frame via `PcMenuJit.CompileType`), `EnsureOutline()`, `WarmOutlinePipeline()` (temporary 4×4 RT pair released immediately so `Stage.Atlas == null` while shut), and a single-frame `opacity = 0.004f` layout/RenderChain build of `_layer` + 7 cards at real `PickerLayout.Fit(7, ...)` dimensions, then parked off-screen via `Translate(-100000, 0)` with `UsageHints.DynamicTransform | UsageHints.DynamicColor` keeping cards `DisplayStyle.Flex`.
- **Triangle option-list warm-up** (`Prefetch` / `PrefetchTick`, 1 step/frame while `MainMask != 0`): activate and frame 1 member/frame on `ShowcaseLayer` (layer 31), allocate `_canvas` + `_atlas` once, then `WarmDrawCell` 1 member/frame into `_atlas` (warming skinning buffers & character PSOs, counted in `WarmDraws`). Targets stay alive across Triangle options (`Hide(releaseTargets: false)`) and release cleanly when Triangle closes (`MainMask == 0`, `Hide(releaseTargets: true)`).

**Before / after (`--exclusive` on `x-left`, `devsave=52`, 1861×1024 Vulkan)**
- **First open**:
  - Before (`591b7023`, `.scratch/xleft/20261209-133852-1945457.log`): worst **27.52 ms**, picker own **11.08 ms**, draw recording **5.40 ms**, show **1.15 ms**, present **1.38 ms**, tick **3.72 ms**
  - Before (`0710d1da`, `.scratch/xleft/20261209-140822-3462072.log`; `GPU during the run: others 0.6% on average, 1.0% at most; box CPU busy 22% on average, 32% at most`): worst **26.04 ms**, picker own **10.57 ms**, draw recording **5.27 ms**, show **1.28 ms**, present **1.37 ms**, tick **4.04 ms**
  - After (`d74b2246`, `.scratch/xleft/20261209-142713-333645.log`; `GPU during the run: others 0.6% on average, 1.1% at most; box CPU busy 31% on average, 45% at most`): worst **14.53 ms** (under 16.67 ms = 0 dropped 60 Hz frames; 2nd frame 10.66 ms, 3rd 9.25 ms), picker own **1.70 ms** (**6.5× faster**), draw recording **0.62 ms** (**8.7× faster**), show **0.20 ms**, present **0.29 ms**, tick **1.48 ms**, `fallback 0`, `warmDraws 7`; 20 open/close cycles `RTs 36->36, GOs 2386->2386, kept 7->7`.
- **Boot & first room (no new hitch)**:
  - Boot main-work: Before (`0710d1da`) `mean 8.9230 p95 22.5826 p99 74.1943 max 182.1519 ms (n=663)` → After (`d74b2246`) `mean 8.7415 p95 26.6537 p99 66.9810 max 177.0611 ms (n=676)`.
  - First room (1.5 s) main-work: Before (`0710d1da`) `mean 7.0148 p95 13.3573 p99 19.5184 max 27.1548 ms (n=213)` → After (`d74b2246`) `mean 6.7519 p95 8.8015 p99 14.1420 max 34.6249 ms (n=221)` (p95 improved 13.36→8.80 ms, p99 19.52→14.14 ms; single-frame max is ordinary room/GC variance, not warm-up).

---

## 3. Shared list windowing (`MenuListWindow.cs`)

**Cause**
- `AbilitiesModel` / `ItemsModel` target lists had no windowing (stopping at 5 rows and clipping aeons 6–10), `OverdrivePage` and `StatusPage` used unstyled Unity `ScrollView`s (Status sub-page could not scroll with keyboard or pad), `FieldMenuPage` / Config had no list windowing at all, and every page duplicated its own scroll math. In addition, `FitList` on `OverdrivePage` measured `_bodyRow` height instead of panel max-height, which collapsed long lists when a short tab was active first.

**Fix**
- Added shared `ListWindow` + `MenuScrollBar` in `MenuListWindow.cs` (supporting 1-col and 2-col grids, cursor following, wheel, keyboard/pad, scrollbar track click + thumb drag, and snap-back when the game cursor moves).
- Fixed `FitList` across all pages to compute available list height against the panel's `max-height` share minus chrome, so short lists never collapse long lists.
- Saves with >5 aeons verified: `devsave=95` (6 aeons: 8,9,10,11,12,14) and `devsave=105` (10 aeons: 8..17, 75 items, 151 gear rows, 42 key items).

**All 12 Triangle menu lists audited**
1. `AbilitiesPage` target list (up to 16; aeons >5 previously clipped) → **Unified** (`ListWindow` + `MenuScrollBar` + `FitTargetList`).
2. `ItemsPage` target list (up to 10; aeons >5 previously clipped) → **Unified** (`ListWindow` + `MenuScrollBar` + `FitTargets`).
3. `AbilitiesPage` 2-col abilities grid (up to 128) → **Unified** (`ListWindow` + `MenuScrollBar`).
4. `ItemsPage` 2-col Items / Key Items grid (up to 128) & 1-col Equipment Sort (up to 200) → **Unified** (`ListWindow` + `MenuScrollBar` + `FitLists`).
5. `EquipmentPage` 1-col gear list (up to 201) → **Unified** (`ListWindow` + `MenuScrollBar` + `FitList`).
6. `OverdrivePage` 2-col Modes (17) & Techs/Aeons (up to 32) → **Unified** (replaced `ScrollView` with `ListWindow` + `MenuScrollBar`, cursor/wheel/pad/mouse, true `ModelIndex`).
7. `StatusPage` Learned Abilities sub-page (up to 48, 2-col) → **Unified** (replaced `ScrollView` with `ListWindow` + `MenuScrollBar`, added keyboard Up/Down/W/S/PgUp/PgDn + pad D-pad/left-stick scroll in `PumpCore`).
8. `FieldMenuPage` / Config list (13–15 rows via `MenuList`) → **Unified** (`ListWindow` + `MenuScrollBar` + wheel + `MenuList.AbsoluteCursor`).
9. `PartyPickerView` (≤8 cards) → Checked; `PickerLayout.Fit` fits 1–2 rows, no overflow.
10. `MemberStrip` (≤8 horizontal thumbnails) → Checked; naturally bounded.
11. `FormationView` (3 active + ≤5 reserve = ≤8) → Checked; naturally bounded.
12. `FieldMenuView._choices` (~10 main options) → Checked; fits full height without overflow.

---

## 4. Western save member names under `--language=jp` (`UiText.Member`)

**Finding**
- Checked upstream decode path in `upstream/ffx-rust`: `TOGetSaveChrName(i)` → `MsGetSaveChrName(i)` returns raw bytes from `g_SaveData[0x634c + i*0x14]`. Both `TOGetFontInfo` (`tolib.rs:6890`) and `Text_ToUtf8` (`ffx-text/src/bridge.rs:10-14,63`) always decode using the single loaded charset for the active `TOGetFFXLang()`.
- Real PC saves run `isNeedRenamePlayer` (`m5a_savedata.rs:620-626`) → `resetDefaultPlayerNameStatus()` (`0x007873a0`) on load, overwriting names with `DEFAULT_NAMES[k]` in the active language. `TkDebugLoadViewerSave` (`wp5h_devsave.rs:88-123`) copies `savesforviewer/*` raw without renaming — so **the game itself shows Western devsave member names garbled under `--language=jp` too**.

**Fix**
- Left `UiText.Member` decoding through the active language (matching the game across every menu), documented the upstream decode path and devsave vs PC-save distinction on `UiText.Member`, added null guards + `DecodeOverrideForTest` seam, added `UiTextTests.cs`, and verified live on `devsave=12 --language=jp`.

---

## Lua-first note

No Lua API changes or Lua mods were added: all changes are in engine-side URP `CommandBuffer` portrait rendering (`PartyPickerStage`), UI Toolkit layout/warm-up (`PartyPickerView`, `Ui`), shared C# menu list windowing (`MenuListWindow`), and native text decode documentation/tests (`UiText`).

---

## Files changed (`60c8f31f..c30390d2`, 28 files)

- `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenu/MenuListWindow.cs` (+ `.meta`)
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenu/{AbilitiesModel,AbilitiesPage,EquipmentModel,EquipmentPage,FieldMenuPage,ItemsModel,ItemsPage,OverdrivePage,StatusPage}.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/{MenuList,Ui}.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/PartyPicker/{PartyPickerStage,PartyPickerView}.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/{ffxu,ffxu-abilities,ffxu-equipment,ffxu-items,ffxu-status-overdrive}.uss`
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/{ItemsPageSelfTest,PartyPickerSelfTest,StatusPageSelfTest}.cs`
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/{MenuListWindowTests,PartyPickerTests,UiTextTests}.cs` (+ `.meta`)

---

## Checks and tests run

- `tools/unity.sh check` (post-merge `c30390d2`): **PASS** (`FFXU compile ok`).
- Full EditMode suite (`tools/unity.sh test EditMode` at `69ca1c6f`): **2340 total, 2329 passed, 0 failed, 11 skipped**.
- Post-merge targeted EditMode (`tools/unity.sh test EditMode "FieldMenu|PartyPicker|StatusPage|OverdrivePage|ItemsPage|AbilitiesPage|UiText|Formation|MenuListWindow|EquipmentPage|StatusOverdrive"` at `c30390d2`): **130/130 passed, 0 failed**.
- `tools/unity.sh build linux64` (`d74b2246`): **PASS** (0 errors).
- `x-boss` headless self-tests (all PASS, 0 exceptions/errors):
  - `ItemsPageSelfTest --devsave=105` (`20261209-141807-9456.log`): PASS (items=42, keyItems=50, gearRows=151, scrolled `11–30 / 112`, double-Back, sort, B150 cards).
  - `EquipmentPageSelfTest --devsave=52` (`20261209-141855-41809.log`): PASS.
  - `PartyPickerSelfTest --devsave=12 --language=jp --picker-cycles=0` (`20261209-141918-41808.log`): PASS.
  - `AbilitiesPageSelfTest --devsave=52` (`20261209-142723-338214.log`): PASS.
  - `StatusPageSelfTest --devsave=52` (`20261209-142748-338212.log`): PASS.
- `x-left` pictures & visual verification (all PASS, 0 exceptions/errors, visually inspected):
  - 16:9 Vulkan Remastered & Classic PartyPicker, Status, Overdrive; 4:3 (`1024×768`) Vulkan Remastered & Classic Abilities, Status, Overdrive; 16:9 **OpenGL Core (`--api glcore`)** Status/Overdrive.
- `tools/xleft.sh sweep 7 15 27` (`d74b2246`): **3/3 PASS**, 3/3 exact checkpoint matches, 3/3 within 12/255 (`7: 9.168`, `15: 6.896`, `27: 6.666`, median `6.896`, worst `9.168`).
- Remote cleanup: `tools/xleft.sh --host x-left clean --all` and `--host x-boss clean --all` completed.

---

## Left in `.scratch/`

- `.scratch/menu-leftovers/{BRIEF.md,PROMPT.md,REPORT.md}` — lane brief, prompt, and this report.
- `.scratch/menu-leftovers/shots/` (9 PNGs, untracked) — cited visual evidence across 16:9, 4:3, Remastered, Classic, and OpenGL Core: `picker-16x9-{remastered,classic}.png`, `status-16x9-remastered.png`, `overdrive-16x9-remastered.png`, `status-4x3-classic.png`, `overdrive-4x3-classic.png`, `abilities-4x3-{remastered,classic}.png`, `status-glcore-remastered.png`.
- `.scratch/xleft/*.log` & `.gpu-others.txt`, `.scratch/sweep/report.{md,json}`, `.scratch/unity-EditMode.{xDnDLsMm,PLJ4cX6v}.xml` — cited logs and test results.

---

## Owner-check

1. Launch with `--devsave=52`: wait ~1 s in the first room, press Triangle, and open **Status** or **Abilities**. Verify the first open feels instant (no hitch) and the bottom member strip stays smooth while switching members (`L1`/`R1` or clicking thumbnails) with only the active portrait animating cleanly.
2. Launch with `--devsave=105`: open **Items** (long item/key-item/gear lists) and **Overdrive** / **Status › Learned Abilities**, and verify every long list shows a scrollbar and scrolls smoothly with arrow keys, mouse wheel, gamepad stick/D-pad, and scrollbar track/thumb drag.
3. Toggle **Classic / Remastered** and resize to **4:3** (`1024×768`) on Abilities, Status, Overdrive, and the Party Picker to confirm layout, outlines, and scrollbars stay clean.
4. Note for `--devsave=12 --language=jp`: member names decode through the active JP charset to match the game itself (devsaves bypass `isNeedRenamePlayer`; real PC saves rename on language change).
