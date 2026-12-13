land with follow-ups
reviewed head 111dbfb16

# Independent review of lane B277 `party-bars`

Original implementer head: `d797d2596` (uncommitted `REPORT.md` had `PENDING` entries for `hurt-16x9`, cost, and sweep).
Review fixes commit: `352956403`; merged `ffxu-dev` (`fdd97c9a5`) cleanly at `111dbfb16`.

## Findings

1. **S.Lv maths against the game & Tidus's bar in `shots/hurt-21x9-remastered.png` (verified correct, not a bug).**
   - `ply_save` offsets match `upstream/ffx-rust` (`crates/ffx-battle/src/save.rs`, `docs/formats/save.md`, `crates/ffx-auto/src/table.rs`, `crates/ffx-battle/src/minor.rs`): base `0x0113_205c`, stride `0x94`, `+0x18` current AP toward next S.Lv (`MsGetSaveNextAP` = `0x0113_2074`), `+0x3b` `slv_available` (capped at 99 by `MsSaveAddAP`), `+0x3c` `slv_spent` (matching `sphere_grid.rs` and `status_overdrive.rs`).
   - Next-AP rule matches `MsGetNextAP` (`crates/ffx-battle/src/menu.rs:233-247`): `slv_sum = slv_available + slv_spent`; `> 100` reads `i32` at `ply_rom` record `+0x14` (`22000`), else `next_ap(slv_sum, u8@+0x11, u8@+0x12, u8@+0x13)`.
   - **Explanation of Tidus's nearly-full bar with `S.Lv 0` on developer save 11:** Verified directly against the game's `ply_rom.bin` (`cubic=2, quad=0, lin=5, cap=22000` for characters `0..7`) and `savesforviewer/11`: Tidus (`chr=0`) has `slv_available=0`, `slv_spent=5` (`slv_sum=5`), `total_ap=107`, `ap=31`. Levels `0..5` cost `5+10+15+20+26 = 76` AP (`76 + 31 = 107`), and `next_ap(5) = 5*6 + 2*125/100 = 32`. His bar is **31/32 = 96.9%** full (1 AP short of S.Lv 1; the ~3% dark gap on the right is visible at max UI scale in `shots/full-16x9-max-remastered.png`). Yuna (`3/32 = 9.4%`), Lulu (`1/32 = 3.1%`), and Wakka (`10/32 = 31.3%`) likewise match their exact save bytes.
   - **S.Lv 0 / AP 0 empty bar verified live** on developer save 7 (`shots/review-devsave7-{remastered,classic}.png`): Wakka (`chr=4`, `slv=0`, `ap=0/15 = 0.0%`) renders a clean empty track with zero lavender fill pixels.

2. **Aeons still drew an empty S.Lv bar track (Medium — fixed in `352956403`).**
   - `PartyBars.SlvProgress(..., isAeon: true)` returned `0f`, hiding the fill element (`DisplayStyle.None`), but left the 4 px `.field-party-bar` / `.formation-bar` track visible in `FieldMenuView.cs` and `FormationView.cs`.
   - Fixed so `Ui.Show(_slvFill.parent, !isAeon)` hides the S.Lv track itself for aeons (`id >= 8`) while preserving the visible empty track for playable characters with S.Lv 0 / AP 0.

3. **Dead USS selector typo for maxed S.Lv (Medium — fixed in `352956403`).**
   - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/ffxu.uss:27` used `.field-party-slv-max .field-party-bar-slv`, whereas `PartyBars.SlvMaxClass` applies `party-slv-max` onto `.field-party-level` (`FieldMenuView.cs:411`). Fixed to `.field-party-level.party-slv-max .field-party-bar-slv` and covered in `PartyBarsTests.FieldPartyUssMatchesB94ColoursAndClassicSquareRule`.

4. **Missing ABI struct size/layout check & weak Rust ABI guard test (Medium — fixed in `352956403`).**
   - Added compile-time size/align assertions (`size_of == 12`, `align_of == 4`) and field-offset tests (`offset_of!`) in `native/ffx-unity-core/src/status_overdrive.rs`, plus `FfxGame.PartyApEntrySize = 12`, `[StructLayout(LayoutKind.Sequential, Size = 12)]`, a one-time static `Marshal.SizeOf<PartyApEntry>()` guard in `FfxGame.StatusOverdrive.cs`, and `PartyBarsTests.PartyApEntryStructLayoutMatchesNativeAbi` checking size and every field offset.
   - `abi::status_overdrive::tests::party_ap_abi_rejects_null_game_null_out_and_short_cap` previously passed `null_mut()` as `g` in all three cases, so removing the `out.is_null()` or `cap < 8` guard would not fail the test. Updated to pass `std::ptr::dangling_mut::<Game>()` for the null-out and short-cap (`7`, `0`) cases.
   - Note: `REPORT.md` also misstated `ffxu_party_ap_progress`'s error return as `-1`; the actual C ABI returns `uint32_t` (`8` when `PLY_ROM` is mapped, `0` otherwise), allocates nothing, and never writes to guest memory.

5. **Inaccurate `--party-bars-hurt` doc/log claim & unfinished `REPORT.md` checks (Low — fixed in `352956403` and completed here).**
   - `PartyBarsSelfTest.HurtAndEarnApViaBattle` ends battle via `RequestBattleWin()`, which does not award AP; fixed the log line and `docs/dev-tools.md` description.
   - Completed the `PENDING` `hurt-16x9` (with hurt Formation + live Potion heal), exclusive `x-left` cost measurement with isolated `party-table-gc`, and `sweep 7 15 27` on the synced `111dbfb16` player.

## Fixes & commits

- `352956403` `lane(party-bars): review fixes: aeon S.Lv bar, max-SLv USS, ABI checks`
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenuView.cs`, `FormationView.cs`: hide S.Lv track element (`_slvFill.parent`) for aeons (`id >= 8`).
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/ffxu.uss`: fix `.field-party-slv-max` -> `.field-party-level.party-slv-max`.
  - `native/ffx-unity-core/src/status_overdrive.rs`, `abi/status_overdrive.rs`, `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.StatusOverdrive.cs`: add Rust + C# struct size/offset checks and strengthen null-out/short-cap ABI tests with non-null sentinel `g`.
  - `unity/FFXUnity/Assets/FFXU/Tests/EditMode/{PartyBarsTests,FieldMenuPagesTests,FormationTests}.cs`: add layout/offset test, S.Lv 0 / AP 0 empty-track assertions, aeon hidden-track assertions, and maxed-S.Lv USS check.
  - `docs/dev-tools.md`, `PartyBarsSelfTest.cs`: remove inaccurate "earn AP" claim from `--party-bars-hurt`.
- `111dbfb16` `Merge branch 'ffxu-dev' into lane/party-bars` (clean merge of `fdd97c9a5`).

## Checks

- **Native (`tools/native.sh clippy`, `tools/native.sh test`, `build linux`, `install-unity linux`):**
  - `tools/native.sh clippy`: **PASS** (0 warnings).
  - `tools/native.sh test`: **PASS** (0 failed, 0 game-gated tests skipped), including `party_ap_progress_returns_none_when_ply_rom_unloaded`, `party_ap_progress_reads_polynomial_post100_and_max_slv`, `party_ap_entry_layout_matches_c_abi`, and `party_ap_abi_rejects_null_game_null_out_and_short_cap`.
  - Installed `libffx_unity_core.so` (built at `111dbfb16`) and built Linux64 player (`FFXU build linux64: Succeeded (0 errors)`); `nm -D` confirmed `0000000000c154d0 T ffxu_party_ap_progress` in both.
- **Unity (`tools/unity.sh check`, EditMode, mutation tests):**
  - `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
  - `tools/unity.sh test EditMode "FieldMenu|PartyPicker|Formation|HpColour|BattleHud|PartyBars"`: **105/105 PASS** (0 failed, 0 skipped; `.scratch/unity-EditMode.x6onmMhd.xml` on `352956403` and `.scratch/unity-EditMode.zVacF42W.xml` on `111dbfb16`).
  - **Reviewer mutation tests (both failed red, then restored to green):**
    1. Mutated `PartyBars.SlvProgress` max-S.Lv clamp (`1f` -> `0f`) -> exit `8`, `PartyBarsTests.SlvProgressComputesRatioClampsOverCapMaxSlvAndAeons` failed (`Expected: 1.0f`).
    2. Mutated `FieldMenuView.cs` aeon track hide (`Ui.Show(_slvFill.parent, !isAeon)` -> `true`) -> exit `8`, `FieldMenuPagesTests.PartyTableRendersBarsForActiveAndReserveWithB94ColoursAndLiveUpdates` failed (`Expected: None`).
- **Cost (`x-left` windowed `--exclusive`, Radeon Vulkan, `111dbfb16` player, `devsave=11`, `1861x1024`, `5 s`):**
  - `GPU during the run: others 0.6% on average, 1.2% at most (21:33:46 gnome-shell:1.2), over 8 samples; GPU busy 32% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 31% at most`
  - `party-table`: **mean 0.0055 ms, p95 0.0187 ms, p99 0.0239 ms** (`n=980`, well within `<= 0.05 ms`).
  - `party-table-gc`: **`0.0 B/call (0/300 calls allocating, 0 B total)`** (zero per-frame allocation; engine `frame-gc` 182 B/frame).
  - Whole-frame work: `main-work mean 4.6353 p95 5.3145 p99 5.6244 ms`, `render mean 1.2261 p95 1.5378 p99 1.7647 ms`, `gpu mean 3.5697 p95 5.3068 p99 5.3711 ms` (`log-scan: 0 exception/error lines`).
- **Visual inspection (all inspected directly):**
  - Existing shots: `full-16x9-{remastered,classic,formation-remastered,formation-classic}.png`, `full-21x9-{remastered,classic}.png`, `full-4x3-{100,max}-{remastered,classic}.png`, `full-16x9-max-{remastered,classic}.png`, `hurt-21x9-{remastered,classic}.png`, `cost-16x9-{remastered,classic}.png`.
  - New review shots (`x-boss` headless Vulkan):
    - `shots/review-hurt-16x9-{remastered,classic,formation-remastered,formation-classic}.png`: Yuna `198/475` (`41.7%`, B94 orange `#ffb044` on both digits and bar even when selected in Formation), Lulu `199/380` (`52.4%`, teal), Tidus `324/520` (`62.3%`, teal), reserve Wakka `618/618` (full); live Potion heal verified (`chr=1 HP 198->398, bar 41.7%->83.8%`).
    - `shots/review-devsave7-{remastered,classic}.png`: Wakka `S.Lv 0, AP 0/15 (0.0%)` reads cleanly empty; Tidus `S.Lv 1, AP 2/15 (13.3%)`.
    - `shots/review-5party-4x3-max-{remastered,classic,formation-remastered,formation-classic}.png`: 5-member party (`devsave=15`, Active 3 + Reserve 2) at 4:3 (`960x720`) and max UI scale (`400%` -> fit cap) fits cleanly with no overlap or clipping, rounded bars in Remastered and square corners in Classic.
- **Sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-bars-review tools/xleft.sh sweep 7 15 27` on `111dbfb16` player):**
  - `7: PASS, checkpoint matched=True, mean=9.259, 23.3 s`
  - `15: PASS, checkpoint matched=True, mean=6.896, 24.8 s`
  - `27: PASS, checkpoint matched=True, mean=6.681, 21.8 s`
  - **3/3 PASS, 3 exact map/update matches, 3/3 within 12/255, median / worst 6.896 / 9.259.**
- **Privacy & cleanup:** `python3 -I tools/check-privacy.py` clean; both `x-left` and `x-boss` cleaned (`clean --all`).

## Follow-ups

- `PartyPickerView.cs` currently flags only `<= 25%` HP and KO on its plinth HP bar (not B94's `< 50%` orange tier) and renders `SLv {N}` inline without an AP bar so 3D model height stays uncrowded. Aligning `PartyPickerView`'s HP bar with B94's `< 50%` orange tier (and optionally adding a compact S.Lv bar if plinth chrome is revised) is a clean follow-up.

## Owner-check text

Open the Triangle menu on any save with a mix of full, hurt, and reserve party members (try both Remastered and Classic looks, 16:9 / 21:9 / 4:3, and 100% vs max UI scale):
- Confirm every party row (active and reserve) shows thin HP, MP, and S.Lv bars neatly below the numbers with no digit overlap; full HP/MP bars read as full, empty (0 HP / 0 MP / 0 AP) bars draw no fill pixels, and Classic uses crisp square bar corners.
- Hurt a party member below 50% HP (orange digits + orange bar), at or below 25% HP (red-orange), or KO (empty bar, KO text wins), and use a Potion or Cure from the menu to confirm the HP bar and colour update live without closing the menu.
- Open Formation and confirm the same HP, MP, and S.Lv bars fit cleanly inside the rows in both looks (including B94 orange HP on the selected row).
- Compare the S.Lv bars against the Status screen's Next AP numbers (for example on Besaid Falls, Tidus has S.Lv 0 with 31/32 AP so his bar sits one pixel shy of full; on Besaid Beach, Wakka at S.Lv 0 and 0 AP reads completely empty).
