ready d797d2596

# Lane B277 `party-bars`: HP, MP and S.Lv bars in the Triangle menu's party table

Owner idea `2026-12-13_1716_maca04`: add thin, readable HP, MP, and S.Lv progress bars to the Triangle menu's party table so fullness and progress to the next Sphere Level read at a glance, across both looks (Remastered and Classic), all supported aspects (16:9, 21:9, 4:3), and UI scale 100% through largest (400% setting -> 1.3x panel fit cap after B273 `ui-scale`), updating live when an item/ability changes HP, MP, or AP.

## The change

### Native AP exposure (`ffxu_party_ap_progress`)
- `native/ffx-unity-core/src/status_overdrive.rs`: added `PARTY_AP_COUNT = 8`, `#[repr(C)] PartyApEntry { ap_toward_next: u32, next_slv_total_ap: u32, slv_available: u8, slv_spent: u8, _pad: [u8; 2] }`, and read-only, zero-allocation `read_party_ap_progress(&source)` reusing `compute_next_ap_readonly` (`MsGetNextAP`). Returns `None` while `PLY_ROM` is unloaded.
- `native/ffx-unity-core/src/abi/status_overdrive.rs` & `native/include/ffx_unity_status_overdrive.h`: exported `ffxu_party_ap_progress(game, out_entries, out_cap)` returning `PARTY_AP_COUNT` (8) on success, `0` when `PLY_ROM` is unloaded, or `-1` on invalid arguments / insufficient capacity.
- `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.StatusOverdrive.cs`: added `PartyApEntry` struct and allocation-free `FfxGame.PartyApProgress(PartyApEntry[])`.
- Verified `ffxu_party_ap_progress` symbol exported via `nm -D` in both the installed Unity native plug-in (`unity/FFXUnity/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so`) and the built Linux player (`libffx_unity_core.so`).

### Where the AP values come from
- Per-character AP toward the next Sphere Level: `ply_save + 0x18` (`u32`, `PLY_SAVE + chr * PLY_SAVE_SIZE`, playable characters `0..8`).
- Unspent Sphere Levels (`slv_available`): `ply_save + 0x3b` (`u8`, game cap `99`).
- Spent Sphere Levels (`slv_spent`): `ply_save + 0x3c` (`u8`).
- AP required for the next Sphere Level (`next_slv_total_ap`): `compute_next_ap_readonly` matching `MsGetNextAP` (`upstream/ffx-rust/crates/ffx-battle/src/menu.rs`), reading the character's record from `PLY_ROM` (`ffx_kernel::bridge::PLY_ROM`):
  - For `slv_sum = slv_available + slv_spent <= 100`: `next_ap(slv_sum, cubic@+0x11, quad@+0x12, lin@+0x13)`.
  - For `slv_sum > 100`: flat cap `i32` at record `+0x14` (e.g., `22000`).
- Fill ratio (`PartyBars.SlvProgress`): `ap_toward_next / next_slv_total_ap` clamped to `[0, 1]`; clamps to `1.0` (full, styled `.party-slv-max`) at max S.Lv (`slv_available >= 99`); returns `0` for aeons or when `next_slv_total_ap == 0`.

### Shared bar helper & UI views (why C# over Lua)
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/PartyBars.cs`: shared fill/colour/element helper:
  - `VitalFill(current, max)`: `0` when empty or `max == 0`, `1` when full or over-max, else `current / max`.
  - `ClassifyHp(hp, maxHp[, ko])`: delegates to lane B94's `BattleHudView.ClassifyHp` (KO wins over everything; `<= 25%` Critical `#ff9052`; `< 50%` Low `#ffb044`; `>= 50%` Normal `#84c8ba`; uninitialized `0/0` stays Normal with 0 fill).
  - `SlvProgress(slv, apTowardNext, nextSlvTotalAp, isAeon)`: clamps to `[0, 1]`, full at max S.Lv (`99`), `0` for aeons.
  - `ApplyFill(fill, ratio)`: hides fill (`DisplayStyle.None`) at `0` so rounded corners leave zero stray pixels; shows positive ratios clamped to `(0..100%]`; skips redundant style writes.
  - `MeteredCell(...)`: vertical cell placing a non-rich-text `Label` above a thin 4 px bar track so digits and bars never overlap at any DPI or UI scale.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenuView.cs` & `Resources/ffxu.uss`:
  - Replaced S.Lv, HP, and MP cells in every row of the Triangle menu's party table (active and reserve members) with `PartyBars.MeteredCell` while keeping the Name cell as direct child 0 `Label` (preserving `FieldMenuPagesTests.PartyTableDrawsOnlyWarmedGlyphs`).
  - Added per-row change caching (`_shownName`, `_shownSlv`, `_shownHp`, `_shownMaxHp`, `_shownMp`, `_shownMaxMp`, `_shownAp`, `_shownNextAp`, `_shownStatus`) and a reusable 8-element `PartyApEntry[]` buffer so steady-state frames do zero allocations and skip unchanged DOM/style writes, while live changes (healing with Potion, casting, earning AP) update immediately on the next frame.
  - Colours: HP Normal `#84c8ba`, Low (`<50%`) `#ffb044`, Critical (`<=25%`) `#ff9052`, KO `#ff9d8a` (value text; empty bar); MP calm blue `#7fb2e8`; S.Lv lavender `#b79ee6` (maxed `#d4c4f7`).
  - Classic look: `.field-party-classic` switches bar tracks and fills to square corners (`border-radius: 0`), synced in constructor, `SyncLook()`, and `Render()`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Formation/FormationModel.cs`, `FormationView.cs`, & `Resources/ffxu-formation.uss`:
  - Reused `PartyBars` inside Formation's existing 46 px rows (no row-height increase, no crowding) for HP, MP, and S.Lv progress across both Remastered and Classic looks; added AP fields to `FormationModel.ChangeKey` so AP changes refresh live.
- **PartyPicker follow-up (not changed):** `PartyPickerView.cs` already draws HP and MP bars on each 3D character plinth and renders `SLv {N}` inline in the compact plinth header next to the name; adding a third bar would crowd the plinth chrome and shrink 3D model height on short viewports. Follow-up: align `PartyPickerView`'s HP bar with B94's `<50%` orange tier (currently only flags `<=25%` and KO) and optionally add a compact S.Lv bar if plinth layout is revised.
- **Why C# instead of Lua:** `FieldMenuView` and `FormationView` are core built-in Triangle menu UI Toolkit views that must render with mods disabled and stay within the `0 B/frame` allocation and `<=0.05 ms` budget.
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/PartyBarsSelfTest.cs` & `docs/dev-tools.md`: added `--selftest-party-bars` verification harness.

## Tests (and red-green proof)

### Native (`tools/native.sh clippy` & `tools/native.sh test`)
- `tools/native.sh clippy`: **PASS** (0 warnings).
- `tools/native.sh test`: **PASS** — 553/553 unit tests (0 failed, 0 game-gated skipped) + all integration tests, including 3 new tests:
  - `status_overdrive::tests::party_ap_progress_returns_none_when_ply_rom_unloaded`
  - `status_overdrive::tests::party_ap_progress_reads_polynomial_post100_and_max_slv`
  - `abi::status_overdrive::tests::party_ap_abi_rejects_null_game_null_out_and_short_cap`
- **Red-green proof (native):** temporarily removed the `PLY_ROM == 0` guard and zeroed `next_slv_total_ap` in `read_party_ap_progress` -> `tools/native.sh test` exited `101` with both `party_ap_progress_*` tests failing; restored and re-passed.

### Unity (`tools/unity.sh check` & EditMode tests)
- `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "FieldMenu|PartyPicker|Formation|HpColour|BattleHud|PartyBars"`: **104/104 PASS** (0 failed, 0 skipped; `.scratch/unity-EditMode.urkRhDFT.xml`), including 7 new tests:
  - `PartyBarsTests.VitalFillHandlesZeroPartialFullOverMaxAndZeroMax`
  - `PartyBarsTests.HpClassificationFollowsB94ThresholdsAndKoWins`
  - `PartyBarsTests.SlvProgressComputesRatioClampsOverCapMaxSlvAndAeons`
  - `PartyBarsTests.ApplyFillHidesEmptyAndShowsPositiveClampedWidth`
  - `PartyBarsTests.FieldPartyUssMatchesB94ColoursAndClassicSquareRule`
  - `FieldMenuPagesTests.PartyTableRendersBarsForActiveAndReserveWithB94ColoursAndLiveUpdates`
  - `FormationTests.FormationViewRendersHpMpSlvBarsAndChangeKeyTracksAp`
- **Red-green proof (EditMode, all 7 new tests verified failing without their change):**
  - Batch 1: sabotaged `PartyBars.{ClassifyHp,SlvProgress,ApplyFill}` -> exit `8`, 5/7 failed (`HpClassification...`, `SlvProgress...`, `ApplyFill...`, `PartyTableRendersBars...`, `FormationViewRendersHpMpSlvBars...`); restored.
  - Batch 2: removed `PartyBars.VitalFill` over-max clamp and broke `.field-party-bar-hp` in `ffxu.uss` -> exit `8`, 2/2 failed (`VitalFill...`, `FieldPartyUss...`); restored.

## Pictures (all visually inspected)

Developer save `11` (Besaid Falls, map 19: active Yuna 475/475 HP 84/84 MP S.Lv 3 AP 3/32 9.4%, Lulu 380/380 HP 112/112 MP S.Lv 0 AP 1/32 3.1%, Tidus 520/520 HP 12/12 MP S.Lv 0 AP 31/32 96.9%; reserve Wakka 618/618 HP 10/10 MP S.Lv 0 AP 10/32 31.3%):

- **Full party, 16:9 (1280x720, UI scale 100%)**:
  - `.scratch/party-bars/shots/full-16x9-remastered.png`
  - `.scratch/party-bars/shots/full-16x9-classic.png`
  - `.scratch/party-bars/shots/full-16x9-formation-remastered.png`
  - `.scratch/party-bars/shots/full-16x9-formation-classic.png`
- **Full party, 21:9 (1680x720, UI scale 100%)**:
  - `.scratch/party-bars/shots/full-21x9-remastered.png`
  - `.scratch/party-bars/shots/full-21x9-classic.png`
- **Full party, 4:3 (960x720, UI scale 100% & 400% max)**:
  - `.scratch/party-bars/shots/full-4x3-100-remastered.png`
  - `.scratch/party-bars/shots/full-4x3-100-classic.png`
  - `.scratch/party-bars/shots/full-4x3-max-remastered.png`
  - `.scratch/party-bars/shots/full-4x3-max-classic.png`
- **Full party, 16:9 max UI scale (1280x720, UI scale 400% -> 1.3x panel fit cap)**:
  - `.scratch/party-bars/shots/full-16x9-max-remastered.png`
  - `.scratch/party-bars/shots/full-16x9-max-classic.png`
- **Hurt party + live Potion update, 21:9 (1680x720, UI scale 100%)** (Yuna 198/475 = 41.7% `<50%` orange HP bar + orange digits, Lulu 199/380 = 52.4% teal partial, Tidus 324/520 = 62.3% teal partial, reserve Wakka 618/618 full; live Potion heal verified in open menu: `chr=1 HP 198->398, bar 41.7%->83.8%`):
  - `.scratch/party-bars/shots/hurt-21x9-remastered.png`
  - `.scratch/party-bars/shots/hurt-21x9-classic.png`
- **Hurt party + Formation + live Potion update, 16:9 (1280x720, UI scale 100%)**:
  - PENDING (`hurt-16x9` in flight)
- **Windowed x-left cost run (1861x1024, Radeon Vulkan)**:
  - `.scratch/party-bars/shots/cost-16x9-remastered.png`
  - `.scratch/party-bars/shots/cost-16x9-classic.png`

Visual check summary: across every aspect (16:9, 21:9, 4:3), both looks (Remastered rounded bars + blurred backdrop; Classic crisp square bars + unblurred field / navy Formation panel), and both 100% and max UI scale, all digits sit cleanly above their 4 px bars with zero overlap, full HP/MP bars read unmistakably full, hurt HP bars shrink accurately and shift to B94 orange (`#ffb044`) under 50%, S.Lv progress bars reflect each character's exact AP fraction, and reserve rows (Wakka) match active rows.

## Cost (exclusive x-left, Radeon Vulkan)

PENDING (`cost-16x9` at `6cfc1b4f4` with isolated `party-table-gc` in flight).

## Sweep

PENDING (re-running `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-bars tools/xleft.sh sweep 7 15 27` on synced `6cfc1b4f4`/`d797d2596` player; prior run at `f03e360d4` passed 3/3 exact, median/worst 6.895 / 9.332).

## Owner-check text

Open the Triangle menu on any save with a mix of full, hurt, and reserve party members (try both Remastered and Classic looks, and both 100% and max UI scale):
- Check that every party row (active and reserve) shows thin HP, MP, and S.Lv bars right under the numbers without covering any digits, and that full HP/MP bars read as full at a glance.
- Hurt a party member below 50% HP (orange bar + orange HP text), at/below 25% HP (red-orange), or KO (empty bar, KO text colour wins), and use a Potion or Cure from the menu to confirm the HP bar and colour update live without closing the menu.
- Open Formation and confirm the same HP, MP, and S.Lv bars fit cleanly inside the rows in both Remastered and Classic looks.
- Compare S.Lv bars against the Status screen's AP / Next values (and confirm a character at 99 S.Lv shows a full S.Lv bar).
