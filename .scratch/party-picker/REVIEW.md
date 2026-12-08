review party-picker: land with follow-ups
c95b0a6a

# Review: B150 party-picker

Reviewed `lane/party-picker` (merged `ffxu-dev` at `560dcdde`; original lane code `eae7d7e7`, report `20f46a85`; final reviewed code commit `c95b0a6a`). Confirmed `RoomGraphTests.cs` / `WaterRulesTests.cs` came only from `ffxu-dev` merges; `git diff --stat ffxu-dev...HEAD` contains only B150's native, interop, UI, test and doc files. `upstream/` submodules are untouched and IL2CPP/C# 9 constraints hold (plain `DllImport`, no runtime codegen or reflection-only types).

## Findings and fixes

### High

1. **MenuUp omitted the party picker and custom pages; Target cards left the underlying page open and driving; MemberStrip left stale 3D outline marks** (`96df9ee6`)
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Ui.cs:362,377` and `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenuView.cs:34-44`: `Ui.MenuUp()` did not check `_field.PickerOpen` or `_field.AnyPageOpen`. While the picker cards were up, `_menu` was hidden so no `MenuList` was shown and `MenuUp()` returned `false` (auto-hiding the mouse cursor and letting `ClickToMoveController` think no menu was up). Added `PickerOpen` and `AnyPageOpen` to `FieldMenuView` and wired both into `Ui.MenuUp()` and `MenuUpReasonForTest()`.
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenuView.cs:97-115`: While `PickerMode.Target` ("Use on whom?") was open over `ItemsPage` / `AbilitiesPage`, `FieldMenuView` kept `p.Show(p == open)` instead of `p.Show(p == open && !cards)`. The `Items` panel bled through behind the picker panel and kept `ItemsPage._rows.GameMenuOpen() == true` (with `HoverSelects = true`), letting hover/clicks on peeking rows behind the picker send taps into the game (B29 violation). Fixed to hide pages while `cards` is true, skip rendering hidden pages, add `!s.World.SceneLoading`, and always call `_picker.Render(..., field && !formationOpen, ...)`.
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/PartyPicker/PartyPickerView.cs:188-193,265-270`: In `PickerMode.Page` (`MemberStrip`), `_stage.SetMark(...)` was never updated, so the strip kept stale cursor/hover outlines from `PickerMode.Select` and did not move the outline after L1/R1 or strip clicks. Added `SyncStripMarks()`.
   - Tests: `FieldMenuPagesTests.ShowingAndHidingAPageUpdatesItsOpenFlagAndRowsDriveGate` + live `MenuUpForTest`, `AnyPageOpen == false`, and strip outline-mark assertions in `PartyPickerSelfTest.cs`.

2. **B29 / B102 double-confirm, mid-walk state-change, and held-scroll races** (`cd813ed3`, `b0ef6bdc`, `c95b0a6a`)
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/PartyPicker/PartyPickerDriver.cs:75-180`: `Click` / `ConfirmAll` accepted clicks while a prior Confirm/Cancel was still in flight (`_lastWasCommit`) or while `Target` was in a non-input-ready animation state, allowing a rapid second click to queue behind an item use and fire a second `ScanConfirm` when `CtrlState` returned to 5 (B102 double-use). Also lacked origin invariants (`_originOption`, `_originSingle`, `_originCharacter`, `_sawReady`), so a walk could resume after leaving `InputReady` or confirm a different member/option. Fixed by observing state transitions on entry to `Click`/`ConfirmAll`/`Cancel`, refusing clicks while a commit is in flight or `Target` is animating, aborting if `InputReady` drops or option/single/character changes, and preserving an active walk on repeated clicks of the same row.
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/PartyPicker/PartyPickerView.cs:404-422`: `PlayerActed()` checked `wasPressedThisFrame` instead of `isPressed`, so holding an arrow/WASD/D-pad key (game scroll auto-repeat) while clicking did not abort the driver. Switched to `isPressed` while busy/owning taps.
   - Test: `PartyPickerTests.RapidSecondClickAndAnimationTransitionsNeverDoubleConfirmOrPickWrongMember`.

### Medium

3. **Native header include, ABI smoke tests, and C# corrupt-buffer guards** (`3cd5dac7`)
   - `native/include/ffx_unity.h:44`, `native/include/ffx_unity_party_picker.h:26-28`, `native/ffx-unity-core/tests/smoke.c:33-37`, `native/ffx-unity-core/src/abi/party_picker.rs:34-48`: `ffx_unity.h` omitted `#include "ffx_unity_party_picker.h"`, the header layout comment omitted mode `0` (prefetch), and there were no C smoke or Rust ABI tests for null handle / null buffer / short capacity `< 64`. All added; every guest address verified against `upstream/ffx-rust` (`g_TkMenuPlayers`, `g_TkMenuMainOptions`, `MenuItem_TargetWindowCtrl_008c7430`, `PLAYER_MODELS`, `g_PlySave`), zero allocation while shut, read-only outside `#[cfg(test)]`.
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/PartyPicker/PartyPickerState.cs:65-80`: Unknown mode bytes (`b[12] > 3`) returned `true` and populated `Rows`, and negative cursor bytes other than `-1` (e.g. `-2`) were not clamped to `-1`. Fixed and tested in `PartyPickerTests.TheRecordDecodesAndARecordOfAnotherKindIsRefused`.

4. **Steady-state 404 B/frame GC while open, outline prewarm, Blit fallback, and Esc pause freeze** (`b067f508`)
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/PartyPicker/PartyPickerState.cs:107-120`, `PartyPickerModel.cs:77-118`, `PartyPickerView.cs:156-210`: While open, `RenderCore` rebuilt `_model.Build` on every game update, allocating 7 interpolated `ModelName` strings and 7 `Convert.ToBase64String` lookup keys per update (~227 B/frame over shut baseline). Added a static cache to `ModelName` and zero-allocation `PartyPickerModel.ChangeKey` (matching `FormationModel.ChangeKey`), skipping model/stage/UI rebuilds when nothing changed. Open GC dropped from 404 B/frame to 193 B/frame (17 B/frame above the 176 B/frame shut baseline).
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/PartyPicker/PartyPickerStage.cs:168-190,231-249,470-480,558-595`: Prewarmed `PortraitOutline` shader/material during option-list prefetch (`WarmOne`), kept `CommandBuffer` across `Hide()` (releasing RTs on `Hide()` and `CommandBuffer` in `Dispose()`), added a `cmd.Blit(_canvas, _atlas)` fallback if `_outline == null`, synced stage backdrop in `PartyPickerView.SyncLook()` for F7 while paused, and passed `blocked` into `_stage.Tick(..., paused)` so FFXU's Esc menu freezes the idle clock immediately.
   - Test: `PartyPickerTests.ChangeKeyIsStableAcrossIdleUpdatesAndModelNamesAreCached`.

### Low

5. **Classic strip border USS selector and Remastered greyed-cursor border** (`ba90157c`)
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/ffxu-party-picker.uss:91-102,303-306`: `.picker-classic .picker-strip` was a descendant selector and never matched `MemberStrip.Root` (which carries both classes). Added `.picker-strip.picker-classic`. Also kept `.picker-card-cursor.picker-card-greyed` border consistent in Remastered and Classic.

## Checks (at `c95b0a6a`)

- **Native**: `tools/native.sh clippy`, `build linux`, `install-unity linux`, `test` — PASS (clippy clean; `ffxu_party_picker_state` exported; 352 unit tests: 350 passed, 2 ignored, 0 failed, including `abi::core::tests::c_header_calls_the_library`, `abi::party_picker::tests::abi_rejects_null_game_null_buffer_and_short_cap`, and 5/5 `party_picker` tests; all integration tests and doc-tests 0 failed).
- **Unity compile & EditMode**:
  - `tools/unity.sh check`: `FFXU compile ok`.
  - `tools/unity.sh test EditMode "FieldMenu|PartyPicker|Formation|Portrait"`: **102/102 passed** (0 failed).
  - `tools/unity.sh test EditMode` (full suite): **2099 total, 2089 passed, 0 failed, 10 skipped** (known ignores); stamp `editmode-e64017d165328696-ac8896a139dff1e8`.
  - `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- **Live `--selftest-party-picker`** (0 exceptions/errors on all runs; includes `MenuUp`, Target page-hide, and strip outline-mark checks):
  - `x-boss` hidden, Vulkan, `devsave=76` (3 members, 1280×720): **PASS**; first open worst 18.74 ms (picker 6.99 ms max, draw recording 3.23 ms); 20 cycles `models 3->3, live 3->3, RTs 39->39, GOs 1309->1309, managed 85844->85312 KB`.
  - `x-boss` hidden, Vulkan, `devsave=52` (7 members, 1024×768 4:3, with pictures): **PASS**; first open worst 19.61 ms (draw recording 4.05 ms, down from 5.16 ms).
  - `x-left`, Vulkan, `devsave=52` (7 members, 1280×720, `--picker-shots=shots --picker-cost=5`): **PASS**; `GPU during the run: others 1.5% on average, 24.6% at most (21:20:48 FFXUnity.x86_64:23.9,gnome-shell:0.7), over 26 samples; GPU busy 30% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 30% at most`.
    - Shut (1309 frames): main-work `3.61 / 6.05 / 6.53 ms`, render `0.68 / 0.92 / 1.35 ms`, GPU `2.02 / 2.05 / 2.05 ms`, picker `0.0001 / 0.0007 / 0.0010 ms`, GC `176 B/frame`.
    - Open (629 frames): main-work `7.67 / 10.19 / 10.65 ms` (was 8.57), render `3.24 / 3.89 / 4.04 ms`, GPU `3.38 / 3.42 / 3.43 ms`, picker `0.26 / 0.29 / 0.36 ms` (was 0.31), GC **`193 B/frame`** (was 404).
    - First open: worst main-thread work `26.04 ms` (was 28.16), picker max `11.12 ms` (was 12.37), draw recording `5.73 ms` (was 7.30), staging `0.00 ms` (7/7 warmed while shut).
    - 20 cycles: `kept models 7->7, live 7->7, render textures 34->34, game objects 2385->2385, managed 88444 KB->88400 KB`.
  - `x-left`, OpenGL Core (`--api glcore`), `devsave=76` (3 members, 1280×683, 2 cycles, with pictures): **PASS**; models upright, outlines crisp in both looks, 0 exceptions/errors. (Note: first glcore attempt stalled on XWayland `focused False` due to concurrent desktop FFXU windows; second attempt passed cleanly.)
- **Sweep**: `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, median / worst mean RGB diff `6.897 / 9.353` (within 12/255).
- **Privacy**: `python3 -I tools/check-privacy.py` — `privacy: clean`.

## Pictures kept under `.scratch/`

- Original lane sets kept under `.scratch/party-picker/pictures/` (64 PNGs).
- Post-fix review verification sets under `.scratch/party-picker/review-pictures/`:
  - `7m-169/` (16 PNGs, `x-left` Vulkan 1280×720, Remastered + Classic, `-a`/`-b` pairs all verified distinct for idle animation; confirms `Items` panel hidden behind `use-on-whom` and Rikku greyed)
  - `7m-43/` (16 PNGs, `x-boss` Vulkan 1024×768 4:3; confirms all 7 fit in one row and Classic strip border styled)
  - `3m-glcore/` (16 PNGs, `x-left` OpenGL Core 1280×683; confirms upright models, framing head room, and crisp outlines on OpenGL Core)

## Lua-first note

C# is the right choice here: `PartyPickerStage` (3D posing, CommandBuffer, `PortraitOutline` pass), `PickerModelElement` (`generateVisualContent`), and `PartyPickerDriver` (`GameHost.TapUpdates` + per-update state sync) all require engine/input access Lua mods must not have. The USS uses `.ui-panel` and matches `ffxu.uss`'s palette (`ffxu.uss` defines no CSS `--var` tokens). The stacked list pages (Items/Abilities) remain better candidates for Lua exposure.

## Owner check (updated)

Use a save with 3 members and one with 7. In both looks (F7), at 16:9, and at 21:9 or 4:3 if you can:

1. Press Triangle, then choose Status, Abilities, Equipment, Overdrive and Sphere Grid in turn. Each shows the party as cards with 3D models in their battle idle:
   - The game's cursor card is outlined in orange; the mouse cursor stays visible while the picker is open.
   - Members the game won't take are greyed (if the cursor moves onto a greyed row, it remains clearly greyed and refuses confirm).
   - All the cards fit in the panel, and no head or weapon is cut off.
2. Move with the arrow keys and with the pad. Holding an arrow/D-pad key while clicking cancels the click-walk cleanly. Confirm opens the right member. Mouse hover highlights a card, and a click opens that member (a rapid second click never double-confirms). Back and the mouse back button go back.
3. In Status, press L1/R1 (pad) or click a small model in the strip. The shown member changes, and both the strip's highlight and the 3D orange outline follow the active member.
4. In Items, choose Use on an item. "On whom" hides the Items list cleanly behind the cards (no text bleed-through or accidental hover). A click uses the item once on that member (rapid double-clicks do not use a second item), and greyed members refuse.
5. Open and close the menu a few times. Switching the look (F7) while open — including while paused on Esc — restyles cards, strip and backdrop cleanly, and idles freeze while paused.

Expected: the picker always agrees with the game. It never chooses for you, and a click is the same as walking the cursor there and pressing Confirm.

## Notes for the stacked page lanes (B151 items, B152 abilities, B153 equipment)

Land **B150 first**, then merge `ffxu-dev` into B151, B152, and B153:

1. **`Ui.cs` (`MenuUp` / `MenuUpReasonForTest`)**: B150 already adds `PickerOpen` and `AnyPageOpen` to `FieldMenuView` and `Ui.MenuUp()`. B151 (`items-page`) and B152 (`abilities-page`) added the identical `AnyPageOpen` check — merge trivially by keeping B150's line (which also includes `PickerOpen`). B153 (`equipment-page`) added `EquipmentOpen` — drop `EquipmentOpen` in `Ui.cs` since `AnyPageOpen` already covers `EquipmentPage`.
2. **`FieldMenuPage.cs` (`IFieldMenuPage`)**: B150 kept `IFieldMenuPage` compatible with `fb43b6ba` plus `StripHost` (virtual `null` default on `FieldMenuPage`). Both B151 and B152 independently added `Render(Snapshot, FfxGame?, UiText)`, `SyncLook()`, and `Pump(GameHost, Snapshot, bool, double)` to `IFieldMenuPage` with defaults on `FieldMenuPage`. Keep B150's `StripHost` alongside those three methods, and convert B153's special-cased `_equipment` routing in `FieldMenuView` to use the unified `IFieldMenuPage` methods.
3. **`FieldMenuView.cs` (`Render` / `Pump`)**: Keep B150's `p.Show(p == open && !cards)` and `if (open != null) { if (!cards) open.Render(s, game, text); return; }` so `ItemsPage` and `AbilitiesPage` stay hidden and inert whenever `PartyPicker` Target cards are active. In `FieldMenuView.Pump`, pass `blocked || _picker.CardsOpen` to each page's `p.Pump(...)` as an extra B29 guard.

## Follow-ups

- **Seymour live check**: No developer save has guest member Seymour (`c008`); covered in EditMode (`PartyPickerTests`) only.
- **First-open worst frame (26 ms on x-left)**: Prewarming `PortraitOutline` cut draw recording from 7.30 to 5.73 ms, but first-time GPU RT allocation + shader/skinning pipeline warmup + UI Toolkit first display of 7 cards still costs ~26 ms once per session; acceptable for a one-time menu open, or a small future pass could pre-create/warm a 1×1 dummy draw if ever noticeable.
- **Status page styling & layout**: `StatusPage`'s panel stays teal in Classic and its bottom AP/S.Lv/Overdrive row clips below 720p when `MemberStrip` sits above `Ui.Center` (`top: 12%`); belongs to the future Status page lane.
