ready 7ec3008ed

# B389 blitz-tech-menu Report

## Root Cause

In `bltz0200.ebp` (room 347, Blitzball Set Techs), opening a player's technique selection grid opens five overlapping windows simultaneously:

- **Window 0** `(30, 255)`, bare (`msg 27..31`): player's currently equipped technique slots (1..5 rows).
- **Window 1** `(75, 45)`, bare (`msg 21`): background `Set Techs` player roster list (non-interactive while window 4 is open).
- **Window 3** `(180, 30)`, bare (`msg 42..101`): hovered technique description (top band, `y ≈ 7%..26%`).
- **Window 4** `(35, 115)`, plated (`msg 33` Page 1 / `msg 34` Page 2, `flags = 8192`, 32 choices): crude 3-column × 10-row technique grid + `Drop Tech` / `Next Page`.
- **Window 5** `(65, 290)`, bare (`msg 32`): `Current HP` and `Key Techniques`.

Because windows 0 `(30, 255)` and 5 `(65, 290)` overlapped both horizontally and vertically near the bottom edge, `MessageView.SeparateBare()` pushed window 5 upward to keep it inside the viewport, dropping `Current HP` and `Key Techniques` directly on top of the middle of window 4's plated tech grid while window 0 bled out the lower-left edge (as seen in the owner report screenshot). In addition, `bltz0200`'s raw `msg 33`/`34` omitted HP costs, replaced already-equipped techs with `-------` (indistinguishable from unlearned techs), and left window 1 bleeding through window 4's translucent background.

## Changes by Commit

1. **`87c6f84d0` — `lane(blitz-tech-menu): HP/key footer and Remastered Set Techs menu`**
   - **Native read-only reader & ABI**:
     - `native/ffx-unity-core/src/blitz_tech_menu.rs`: read-only zero-allocation reader for `bltz0200`'s Set Techs state (`v10`/`v11` learned masks, `v86`/`v87` uncovered masks, `v15` equipped slots, `v16` unlocked slot count, `v60` base HP, `v61` current HP after passive deductions, `v118` 3 key techniques, `v120[0..=60]` HP costs, `v74` slot, `v75` edit slot, `v81` page, `v85` player id, window 4 cursor) encoded into a fixed 172-byte `"FXBT"` v1 wire record.
     - `native/ffx-unity-core/src/blitz.rs`: exposed `pub(crate) SetupVars` and `pub(crate) window_cursor`; hooked `blitz_tech_menu::read`/`store`/`clear`/`reset` into `blitz::observe`/`reset`.
     - `native/ffx-unity-core/src/abi/blitz.rs`, `native/ffx-unity-core/src/lib.rs`, `native/include/ffx_unity_blitz.h`: exported `ffxu_blitz_tech_menu` with compile-time 172-byte size assertion and null/short-buffer ABI tests.
   - **Unity interop & UI**:
     - `unity/FFXUnity/Assets/FFXU/Interop/FfxGame.Blitz.cs`: P/Invoke `ffxu_blitz_tech_menu` (`BlitzTechMenuRecordBytes = 172`, `BlitzTechMenu(byte[])`).
     - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Blitz/BlitzTechMenuState.cs`: zero-allocation in-place `"FXBT"` v1 decoder, FNV-1a `ContentSignature`, `IsLearned`, `IsUncovered`, `EquippedSlotOf`, `IsKeyTech`, `CostOf`, `IsPassiveHpCostTech`, `ExceedsHpToEquip`.
     - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Blitz/BlitzTechMenu.cs`:
       - **Remastered**: FFXU blitz-card tech selection menu (player/position/slot/page header, 3×10 tech grid with HP cost, learned vs `SET · N HP` vs key-tech cyan vs unlearned `--------` vs empty `·`, passive over-HP red cost, `Drop Tech` / `Next(Previous) Page` action row, and `Current HP` + `Key Techniques` + `Set Techs` with cost footer). Drives window 4 through `MenuList` (`ui.Menu`, `OnePick`, `SetCells`), preserving keyboard, gamepad, and mouse hover/click inputs without suppressing game-handled confirms on empty/set cells.
       - **Classic**: keeps window 4's game look and renders a Classic square white-rimmed footer (`Current HP`, `Key Techniques`, `Set Techs` with cost) cleanly beneath window 4 using `MessageView.TryWindowRect(4)`.
       - `HiddenMessageMask` hides colliding bare windows `0` and `5` in both looks (and window `4` in Remastered).
     - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Blitz/BlitzRadar.cs`: reads `TechMenu` once per game update beside `Scorers`, clears outside matches/setup.
     - `unity/FFXUnity/Assets/FFXU/Runtime/UI/MessageView.cs`: added `TryWindowRect(int id, out Rect rect)`.
     - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Ui.cs`: mounted full-viewport `blitz-tech-menu-layer` above `Messages` and below `Pause`/`_saves`/`_rename`/`Stopped`, wired `HiddenMessageMask` into `Messages.Render` on both game updates and live F7 look switches, and wired `BlitzTechMenu.Cover`.
     - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/ffxu.uss`: added `.blitz-tech-*` styles for Remastered and Classic.
   - **Tests & Docs**:
     - `unity/FFXUnity/Assets/FFXU/Tests/EditMode/BlitzTechMenuTests.cs`: 15 EditMode tests (buffer decode, cell classification, hidden mask, 16:9/21:9/4:3/scaled layout non-overlap, Classic footer placement, live UI Remastered↔Classic+Cover switching).
     - `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/BlitzSelfTest.cs` & `BlitzSelfTest.Menus.cs`: added `--blitz-tech-menu` live Set Techs verification, screenshots, and cost measurement.
     - `docs/dev-tools.md`: documented `--blitz-tech-menu`.

2. **`7ec3008ed` — `lane(blitz-tech-menu): polish Remastered/Classic alignment and 1x cost`**
   - Found during live screenshot inspection:
     - `BlitzTechMenu.HiddenMessageMask`: also hides non-interactive background window 1 (`Set Techs` roster list) in Remastered (while keeping window 3 hovered tech description visible above the card) so roster text no longer bleeds through the Remastered card; Classic keeps windows 1 and 4 untouched.
     - `BlitzTechMenu.ClassifyCell`: checks `EquippedSlotOf(techId) >= 0` before `IsLearned(techId)` so pre-equipped story techs (such as Tidus's `Sphere Shot` at Luca halftime) display clearly as `SET · 90 HP` in the Remastered grid.
     - `BlitzTechMenu.ComputeRemasteredLayout` / `ApplyRemasteredLayout`: tightened footer reserve and switched card height to `StyleKeyword.Auto` to eliminate bottom dead space (`446px` snug card height at 720p).
     - `BlitzTechMenu.ComputeClassicFooterRect` / `PlaceClassicFooter`: aligns Classic footer width and left edge directly to window 4 when available.
     - `BlitzSelfTest.Menus.cs`: resets speed to `1.0` during `TechMenuDrill` for genuine 1× steady-state frame cost, verifies Down then Up cursor return (`0 -> 1 -> 0`) so Window 3 tech description is captured above the card in all 4 screenshots, and updates `docs/dev-tools.md` recipe.
     - `BlitzTechMenuTests.cs`: added pre-equipped tech classification test and updated hidden-mask / Classic window-4 alignment assertions.

## Why C# Instead of Lua

`BlitzTechMenu` must atomically coordinate with `MessageView`'s `hiddenMask` on both game updates and live F7 look switches (to suppress colliding bare windows `0`/`5` and Remastered's `1`/`4`), anchor the Classic footer to `MessageView.TryWindowRect(4)`, and route mouse hover/click directly into window 4's game cursor via `MenuList` (`GameHost.TapUpdates`). Read-only Lua mods cannot suppress `MessageView` windows or drive game choice cursors, and this fix must also work with Lua mods disabled.

## Red-First Tests

1. **Native (`blitz_tech_menu::tests`)**:
   - Written against a stub returning default empty `BlitzTechMenu` before implementation:
     - Failed: `reads_tech_menu_hp_key_techs_equipped_and_costs_on_page_1`, `page_2_message_sets_page_flag_and_page_index`, `encodes_172_byte_wire_record` (3 failed, 1 passed: `inactive_outside_setup_or_when_set_techs_closed`).
   - After implementation: 5/5 passed (plus `abi::blitz::tests::tech_menu_abi_refuses_null_and_short_buffers`).
2. **EditMode (`BlitzTechMenuTests`)**:
   - Written against stub `BlitzTechMenuState`/`BlitzTechMenu` before implementation:
     - Failed: 14/14 failed against stub.
   - After implementation and polish: 15/15 passed (`139 passed, 0 failed, 0 skipped` across `Blitz|QuitCodes|SelfTestRetapGuard|FloatSortGuard`).

## Archive Census

### Blitzball Scripts (`bltz*.ebp`)

| Script | Role | Has Set Techs (`msg 33`/`34`)? |
| --- | --- | --- |
| `bltz0000.ebp` | Luca story match | No |
| `bltz0002.ebp` | Exhibition / League / Tournament match | No |
| `bltz0005.ebp` | Blitzball tutorial (`map 355`) | No |
| `bltz0006.ebp` | Match variant | No |
| `bltz0200.ebp` | Stadium & half-time team menus (`map 347`) | **Yes** (`msg 20..35`, `msg 42..101`) |
| `bltz0201.ebp` | Half-time & full-time results (`map 212`) | No |

### `bltz0200` EBP Variants (All 4 Shipped Variants)

| Variant | Variable Count | All 14 Set Techs Vars (`v10,v11,v15,v16,v60,v61,v74,v75,v81,v85,v86,v87,v118,v120`) |
| --- | --- | --- |
| `bltz0200.ebp` | 143 | Identical storage, types, lengths, offsets |
| `cn_bltz0200.ebp` | 143 | Identical storage, types, lengths, offsets |
| `psv_bltz0200.ebp` | 143 | Identical storage, types, lengths, offsets |
| `psvcn_bltz0200.ebp` | 143 | Identical storage, types, lengths, offsets |

### `bltz0200` Language Text Tables (All 8 Shipped Languages)

| Language | `msg 33` (Page 1) | `msg 34` (Page 2) |
| --- | --- | --- |
| `jp`, `us`, `de`, `fr`, `it`, `sp`, `kr`, `ch` | Present (`flags = 8192`, 32 choices) in all 8 | Present (`flags = 8192`, 32 choices) in all 8 |

## Pictures Inspected

Every picture below was fetched from `x-left` (run `20261215-203627-2823948`, commit `7ec3008ed`, developer save 24, Luca halftime `bltz0200` Set Techs on Tidus) and inspected visually:

1. **`.scratch/blitz-tech-menu/shots/028-techmenu-1280x720-remastered.png`** (16:9 `1280x720`, Remastered):
   - Shows the FFXU Remastered Set Techs blitz card (`card=(73,248,1455x446)` in panel space) cleanly below Window 3 (`Jecht Shot / HP Cost: 120 SH +5 / Knocks away up to two opposing players.`, `w3=(563,65,250x191)`), with zero text overlap and window 1 roster text hidden so nothing bleeds through the card.
   - Header displays `LF Tidus · Slot 1/1` (left) and `Page 1 / 2 · 1 learned` (right).
   - 3×10 grid shows the gold cursor on cell 0 (`▸ Jecht Shot` / `120 HP`), cell 2 highlighted as equipped (`Sphere Shot` / `SET · 90 HP`), subtle unlearned (`-------`) and empty (`·`) cells, and `Drop Tech` (`Clear slot`) + `Next Page` (`Page 2 ›`) on the bottom action row.
   - Footer inside the card displays `Current HP 166`, `Set Techs: [1] Sphere Shot 90 HP`, and `Key Techniques: Venom Tackle · Drain Tackle 2 · Anti-Venom 2` with balanced bottom padding.
2. **`.scratch/blitz-tech-menu/shots/029-techmenu-1280x720-classic.png`** (16:9 `1280x720`, Classic):
   - Keeps the Classic game look (Window 3 description above, Window 1 roster left, Window 4 plated 3-column grid `w4=(87,249,1505x459)` with `▸ Jecht Shot`, dashes, `Drop Tech`, `Next Page`), with colliding bare windows 0 and 5 hidden (no text inside the grid).
   - Classic square white-rimmed footer sits cleanly underneath Window 4 (`footer=(73,718,1455x58)`, 10px clearance below `w4.yMax=708`), showing `Current HP 166`, `Set Techs: [1] Sphere Shot 90 HP`, and `Key Techniques: Venom Tackle · Drain Tackle 2 · Anti-Venom 2`.
3. **`.scratch/blitz-tech-menu/shots/030-techmenu-1680x720-remastered.png`** (21:9 `1680x720`, Remastered):
   - Same Remastered layout centered in the 21:9 frame (`card=(323,248,1455x446)`, `w3=(813,65,250x191)`): Window 3 description cleanly above, `Jecht Shot 120 HP` focused, `Sphere Shot SET · 90 HP` distinct, `Drop Tech` / `Next Page` aligned, and full HP / Set Techs / Key Techniques footer with zero clipping or overlap.
4. **`.scratch/blitz-tech-menu/shots/031-techmenu-1680x720-classic.png`** (21:9 `1680x720`, Classic):
   - Classic Window 4 (`w4=(359,249,1505x459)`) centered in 21:9 with colliding windows 0 and 5 removed, and the Classic square white-rimmed footer (`footer=(323,718,1455x58)`) cleanly positioned 10px underneath Window 4 with zero overlap or truncation.

(Also inspected the owner report screenshot `/data/projects/ffx-unity/.scratch/owner-2026-12-15b/reports/2026-12-15_1523_bltz02/screenshot.png` first to confirm the exact failure mode.)

## Frame Cost (`x-left`, `--exclusive`, Vulkan, 1× game speed, map 347)

Run `20261215-203627-2823948` (`7ec3008ed`):
`GPU during the run: others 0.6% on average, 1.0% at most (20:36:49 gnome-shell:1.0), over 109 samples; GPU busy 51% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 33% at most`

| Mode | Frames | Main-thread work (mean / p95) | Render thread (mean / p95) | GPU (mean / p95) | GC alloc/frame |
| --- | --- | --- | --- | --- | --- |
| Remastered (`techmenu-remastered`) | 3291 | 1.6875 / 2.2522 ms | 0.5764 / 0.7335 ms | 1.2372 / 1.6864 ms | 337 B |
| Classic (`techmenu-classic`) | 3912 | 1.4689 / 1.9561 ms | 0.4522 / 0.5766 ms | 0.9824 / 1.0384 ms | 1263 B |

## Checks

| Command | Result |
| --- | --- |
| `tools/native.sh clippy` | PASS (0 warnings) |
| `tools/native.sh test` | PASS (`865 passed; 0 failed; 4 ignored`) |
| `tools/native.sh build linux && tools/native.sh install-unity linux` | PASS (`0000000000c26f10 T ffxu_blitz_tech_menu` verified in `Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so`) |
| `tools/unity.sh check` | PASS (`FFXU compile ok`) |
| `tools/unity.sh test EditMode "Blitz\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard"` | PASS (`total="139" passed="139" failed="0" inconclusive="0" skipped="0"`) |
| `tools/unity.sh build linux64` | PASS (`Succeeded (0 errors)`; bundled `.build/player/linux64/FFXUnity_Data/Plugins/x86_64/libffx_unity_core.so` exports `ffxu_blitz_tech_menu`) |
| `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-tech-menu tools/xleft.sh run --exclusive --timeout 295 -- --devsave=24 --assume-focus --mute --selftest-blitz --blitz-tech-menu --blitz-speed=8 --blitz-match-speed=8 --blitz-shot-every=999 --blitz-drill=0 --blitz-warp=62,0 --blitz-warp-story=440 --blitz-cost=6 --blitz-shots=techmenu` | PASS (`exit 0`, `log-scan: ok: 0 exception/error line(s)`, cursor `0->1->0`, 4 screenshots + 1× cost in both looks) |
| `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-tech-menu tools/xleft.sh clean --all` | PASS (`Removed /data/shared/ffxu-runs/blitz-tech-menu (919M)`) |
| `python3 -I tools/check-privacy.py` | PASS (`privacy: clean`) |

## Leftovers in `.scratch/`

- `.scratch/blitz-tech-menu/PROMPT.md` (input prompt)
- `.scratch/blitz-tech-menu/REPORT.md` (this report, committed)
- `.scratch/blitz-tech-menu/shots/{028-techmenu-1280x720-remastered,029-techmenu-1280x720-classic,030-techmenu-1680x720-remastered,031-techmenu-1680x720-classic}.png` (the 4 cited screenshots, untracked)
- All `.scratch/xleft/` logs and `.scratch/unity-*` logs/XMLs removed; `x-left` run directory cleaned.
