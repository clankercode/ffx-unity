ready 7f88c24d

# B153 equipment-page: Triangle › Equipment

## Game state & native reader
- `native/ffx-unity-core/src/equipment.rs` + `abi/equipment.rs` (`ffxu_equipment_state`, wire `"FXEQ"` v1 in `native/include/ffx_unity_equipment.h`, `Interop/FfxGame.Equipment.cs`).
- Update-boundary observer (lock-free, zero allocation while `MainMask & 0x10 == 0`) reads `TkMenuCtrlEquip` (`g_TkMenuSlots[4] + 0x1c`), `g_TkMenuEquipAltMode` (`0x0186a624`), `MENU_EQUIP_LIST_OPEN` (`0x0186a62c`), `EQUIP_WINDOW` (`0x0186a61c`: cursor `+0x48`, scroll `+0x32/+0x34/+0x46`, rows `+0x30`, state `+0x28`), `MENU_ITEM_LIST` (`0x01597770`, including Armour's `0x01000000` unequip row), `g_Equipment` via `ms_get_save_weapon` (names packed for `UiText.GearName`, abilities, slots, `equipped_by`, celestial bit `0x01`/formula `0x11..=0x13`), `YES_NO_WINDOW` (`0x023cc120`, states 21–22 HP/MP drop prompt), `g_TkMenuPlayers`/`MENU_CURRENT_PLAYER_POS` (`0x01841c14`/`0x01841c28`), `g_TkMenuHelpMessage` (`0x01841c00`), and read-only `MsSetSaveParam`-exact stat previews via `chr_ability_map` + `A_ABILITY`.

## Page & inputs
- `EquipmentState`, `EquipmentModel`, `EquipmentDriver`, `EquipmentPage`, and `Resources/ffxu-equipment.uss` draw both Remastered and Classic looks across 4:3–21:9: clickable L1/R1 member strip, member status + colour-coded stat preview deltas, Weapon & Armour slot cards (names, abilities, empty slots, Celestial badge, weapon power/crit/formula), scrollable gear list in exact game order with Equipped/Other-member/Celestial/Unequip badges, lane B80's `GearCompareModel` reused directly, HP/MP drop modal, and live help line.
- Inputs (B29-compliant): keyboard/pad flow directly to the game; mouse hover updates only the compare pane and stat preview; wheel scrolls the list visually; clicks walk the game's non-wrapping list cursor (`Up/Down/L2/R2`), slot toggle, or wrap-aware `L1/R1` strip and confirm; Esc/Back steps back as the game does. Kept in C# for direct B80 `GearCompareModel` reuse and B29 scan-code pacing while keeping `EquipmentState`/`EquipmentModel` cleanly decoupled for future Lua UI.
- Shared hooks kept minimal: `FieldMenuView.cs` (wiring `EquipmentPage.Render/Pump/SyncLook`, +20/-5 lines) and `Ui.cs` (adding `EquipmentOpen` to `MenuUp()`, +2/-1 lines). `FieldMenuPage.cs` untouched. `lane/party-picker` had not added its 3D member strip yet; our header strip is ready to embed it after B150 lands.

## Cases checked, pictures & cost
- Live (`--selftest-equipment-page`): devsaves 52 (Thunder Plains, 16:9), 90 (Mt. Gagazet, 4:3, 17 weapons scrolling), 105 (Airship, 21:9, Celestials Nirvana & Caladbolg) — all 7 members, 4-ability gear, empty slots, armour & unequip row, HP/MP drop modal, single-choice members (Yuna/Rikku), hover-only compare, keyboard & mouse equips, and post-close `Snapshot.Save.Members` readback verified exact. Worn-by-another-member swap badge tested in EditMode (vanilla FFX gear is character-bound).
- Pictures kept in `.scratch/equipment-page/{d52-16x9,d90-4x3,d105-21x9,xleft-16x9}/` (both looks, slots, hover compare, armour, modal).
- Cost (x-left `--exclusive`, 1861×1024, `GPU during the run: others 0.6% avg, 1.1% max; shader 800-1245 MHz, mem 100-875 MHz; box CPU busy 23% avg, 32% max`):
  - Shut: `equipment-page` 0.0000 ms (n=1309); main-work 3.62/6.11/6.51 ms, render 0.74/1.00/1.35 ms, GPU 2.59/3.42/3.44 ms (mean/p95/p99).
  - Open: `equipment-page` 0.0041/0.0114/0.0127 ms (n=1135); main-work 4.16/6.31/7.00 ms, render 0.88/1.18/1.56 ms, GPU 3.02/4.08/4.11 ms.

## Tests & files
- Native: `tools/native.sh clippy && build linux && install-unity linux && test` — 348/348 unit + all integration tests + `c_smoke` PASS (0 skipped).
- Unity: `tools/unity.sh check` ok; `FieldMenu|EquipmentPage|GearCompare` 55/55 PASS; full EditMode 2071/2073 PASS (only 2 failures were `RealDataIsolation` `AfterTest` from concurrent live play per BACKLOG `7f78b8a3`).
- Sweep: `tools/xleft.sh sweep 7 15 27` — 3/3 PASS exact (median/worst mean RGB 6.895 / 9.243). `check-privacy.py` clean. Both box run folders cleaned (`clean --all`).
- Files changed (from `fb43b6ba`): `native/ffx-unity-core/src/{equipment.rs,abi/equipment.rs,abi/mod.rs,lib.rs,game.rs}`, `native/include/{ffx_unity.h,ffx_unity_equipment.h}`, `native/ffx-unity-core/tests/smoke.c`, `native/README.md`, `Interop/{FfxGame.Equipment.cs,README.md}`, `Runtime/UI/FieldMenu/{EquipmentState,EquipmentModel,EquipmentDriver,EquipmentPage}.cs`, `Runtime/UI/Resources/ffxu-equipment.uss`, `Runtime/UI/{FieldMenuView.cs,Ui.cs,README.md}`, `Tests/EditMode/{EquipmentPageTests,FieldMenuPagesTests}.cs`, `Runtime/SelfTests/EquipmentPageSelfTest.cs`, `docs/dev-tools.md`.

## Owner check
Open Triangle › Equip on any save with multiple party members (e.g. Thunder Plains or Airship). Check both looks (F7), verify weapons and armour show full names, abilities, empty slots, and Celestial tags (Caladbolg/Nirvana), switch members via L1/R1 or clicking the top strip, open Weapon and Armour lists, hover items to preview the B80 comparison and coloured stat deltas without moving the cursor, scroll long lists with the wheel, equip via mouse click and keyboard (including HP/MP drop confirmation), and press Esc/Back to close.
