land
reviewed head 370bc6123

Lane report `7a8ac8562` (implementer head `618087d31`), merged with `ffxu-dev` at `8ab9404b5` and `581f0766c`; review fixes are on top (`4c59a1e92`, `59dd84f97`, `ccc9dc81d`, `1dd1a8df6`, `e6aec6299`, `ffb101788`, `58923b237`, `370bc6123`).

# B424 battle-ui-small: review

## Findings

1. **Swapped White/Black Magic learned counts in the Status screen native reader (implementer follow-up, fixed in `4c59a1e92`).**
   - `native/ffx-unity-core/src/status_overdrive.rs:815-816` read `0x44` for `white_learned`/`white_total` and `0x45` for `black_learned`/`black_total`, the opposite of `status_overdrive.rs:839`, `TkMenuCtrlStatus` (`ffx.sym`), and `eiAbmStart` (`abmap.rs:2280-2285`), where `0x45` is White Magic and `0x44` is Black Magic.
   - Fix: extracted shared `CMD_GROUP_SKILL` (`0x40`), `CMD_GROUP_SPECIAL` (`0x41`), `CMD_GROUP_WHITE_MAGIC` (`0x45`), and `CMD_GROUP_BLACK_MAGIC` (`0x44`) constants used by both `read_status` and `read_ability_list`, with failing-first test `status_white_and_black_learned_match_status_rom_groups` (failed red `white_total: 3 != 2`, then passed green).

2. **Duplicate C# quote conversion double-converted explicit closing quotes (`U+201D`) in `MessageView` and `Ui.Loc` (fixed in `59dd84f97`).**
   - Native `message_text::display` (now reached via `Classic::decode_for_display` on all display exports) has slot-level knowledge: it converts Western slot `0x0c` by context while preserving explicit curly slot `0x65` (`U+201D`, covered in `message_text/tests.rs:371-374`) and non-Western quotes. Running `QuoteRules.ApplyOpeningQuotes` a second time in `MessageView.Markup` and `Ui.Loc` corrupted preserved `"\u201d \u201c"` into `"\u201c \u201c"`.
   - Fix: removed the redundant C# `QuoteRules` pass from `MessageView.cs` and `Ui.cs`, deleted unused `Runtime/UI/Text/QuoteRules.cs` (+ `.meta`), updated `Runtime/UI/README.md`, added failing-first C# test `ScanQuoteTests.MessageCleanAndRichDoNotDoubleConvertExplicitClosingQuotes` (failed red: expected `"” “"`, got `"“ “"`), and expanded native quote tests in `abi/classic.rs` (verifying `0x0c` -> `U+201C`, explicit `0x65` -> `U+201D`, and lossless `Classic::decode` -> `U+201D`).

3. **Status tooltip covered `+5` and cut `ALife` to `"ALif"`, and `BattleStatusChipStrip.FitsInRows` undercounted trailing chip margins and single wide chips (lead's still finding, fixed in `ccc9dc81d`).**
   - In `stills-150/06-battle-chips-tooltip.png`, `ALife` was whole in `05-battle-chips.png` but `06` anchored the tooltip bottom-left directly at `+5`'s center, covering `+5` and cutting `ALife` on row 1 above it.
   - `BattleStatusChipStrip.FitsInRows` also omitted Yoga's trailing `margin-right` (`gap`) on every chip, did not reject a single chip wider than `availableWidth`, and had no post-layout geometry check.
   - Fix: updated `FitsInRows` to count trailing `gap` and reject single wide chips, added resolved padding/border measurement and post-layout `VerifyPackedGeometry` fallback in `BattleStatusChipStrip.cs`, added `AvoidClearance = 4f` and strip avoid-rect lifting in `BattleStatusTooltip.PlaceBottomLeftAtPointer`, added live bounds/row/non-overlap assertions in `BattleUiSmallSelfTest.cs`, and added failing-first tests `PackRowsAccountsForTrailingMarginAndSingleWideChip`, `StatusTooltipNeverCoversHoveredChipOrStripRowsAcrossScalesAndAspects` (1920x1080 & 1440x1080 at 85%/100%/150%), and `TooltipMoveAndOverflowStripSteadyFrameAllocateZero` (all failed red first, then green).

4. **Missing 85%/100%/150% x 16:9+4:3 matrix and steady-frame allocation tests for battle list fit and Mods version tags (fixed in `1dd1a8df6`).**
   - Expanded `BattleMenuListFitTests.cs` and `ModsPageUiTests.cs` to cover 85%/100%/150% UI scale at both 1920x1080 (16:9) and 1440x1080 (4:3), and added `SteadyBattleListWithFitLongLabelsAllocatesZero` proving 0 B/frame while steady.

5. **`MenuList` row text labels lost `.ui-copy`, breaking Battle Results gear rows (caught by full EditMode suite, fixed in `e6aec6299`).**
   - Replacing `Ui.Label(Element)` (which adds `"ui-copy"`) with `Ui.Label(Element, "ui-row-label")` broke 7/7 `ResultsGearRowsTests` (`#spoils-gear .br-gear-two-line > Label.ui-copy`).
   - Fix: restored `Text = Ui.Label(Element); Text.AddToClassList("ui-row-label");` in `MenuList.cs` and added a regression assertion in `BattleMenuListFitTests.cs`.

6. **Native quote test clobbered the global `classic()` singleton under parallel `cargo test` (caught by `tools/native.sh test linux`, fixed in `ffb101788`).**
   - `decode_text_turns_opening_double_quotes_by_context` called `ffxu_classic_open` concurrently with `archive_abi_reads_besaid_and_tidus`, causing `archive_abi_reads_besaid_and_tidus` to time out after 90 s (`imported: 0 != 2`).
   - Fix: isolated `decode_text_turns_opening_double_quotes_by_context` onto a private `Classic::default()` and moved the `ffxu_decode_text` C ABI assertions into `archive_abi_reads_besaid_and_tidus`.

7. **New EditMode tests destroyed `FontAsset` via `DestroyImmediate` instead of `TextCoreTestFonts.Destroy` (caught by full EditMode suite & `TextCoreTestFontsTests` after `ffxu-dev` merge, fixed in `58923b237`).**
   - Migrated `BattleMenuListFitTests.cs`, `BattleStatusChipTests.cs`, and `ModsPageUiTests.cs` to `TextCoreTestFonts.Destroy(...)`, eliminating all 24 `BugReportDragTests` cascade failures (`MissingReferenceException: Texture2D destroyed`) and passing `TextCoreTestFontsTests`.

8. **Live 4:3 tooltip dropped onto `ALife` and `+5` on game-tick frames when `Show`/`ShowAtLocal` ran before Yoga laid out newly-shown chips (caught live on `x-boss` at 1440x1080 100%, fixed in `370bc6123`).**
   - When `Show`/`ShowAtLocal` ran while a strip's chips transiently had `0x0` `worldBound` (after `display: none -> flex` before layout), `BattleStatusTooltip` snapshotted `_avoidLocal = default` and never refreshed it when `GeometryChangedEvent` fired post-layout, placing `tip.y = 1008.89` directly over `ALife` (`y = 1075.56`) and `+5`.
   - Fix: `BattleStatusTooltip` now tracks `_avoidContainer` (the strip root) and refreshes `_avoidLocal` live (zero heap allocations) inside `Reposition()` on both initial show and post-layout `GeometryChangedEvent` (triggered by both the tooltip and the strip/chips); `BattleStatusChipStrip.VisibleChipsWorldBound` also caches `_lastValidWorldBound` as a pre-layout fallback so there is no 1-frame flicker; `BattleUiSmallSelfTest` now asserts zero overlap both before and after `Capture("06-battle-chips-tooltip")` across multiple 30 Hz ticks. Failing-first EditMode test reproduced the exact `tip.y = 1008.89` overlap before the fix and passed green after, with `TooltipMoveAndOverflowStripSteadyFrameAllocateZero` still at 0 B.

## Checked, no change needed

- **Shared text path caller safety (`ffxu_decode_text` and `Classic::*` display lookups):** audited all callers across native Rust and C#. Editors (`text_editor.rs`, `kernel_editor.rs`, `enemy_editor.rs`, `ronso.rs`) and Lua `ffxu.data.kernel` / `ffxu.data.message` bypass `Classic` and decode losslessly via `editor_mod::charset::Charset::decode`; `abi/name_entry.rs` already uses `decode_display` for UI display and lossless `Classic::decode` for matching; saves and mod display names are display-only; `Classic::decode` remains lossless.
- **Brief items 1–5 as classes:**
  - Item 1: `MenuList.FitLongLabels` + `BattleListRowFit` keeps `.ui-count`, `.ui-cursor`, and `.ui-gear-mark` non-shrinking (`flex-shrink: 0; text-overflow: clip`) and steps down font size/letter-spacing and 2-line wrap before ellipsis across all battle lists.
  - Item 2: `BattleStatusChipStrip` + `BattleStatusTooltip` shared by `#targets` and `SensorView` `#sensor-status-pills`, 2 saturated rows before `+N`, hover tooltips on every chip and `+N`, bottom-left anchored at pointer and lifted cleanly above the strip.
  - Item 3: `Classic::decode_for_display` (`message_text::display`) gives context-based opening quotes (`U+201C`) across Scan and all FFXU display text exports without double conversion.
  - Item 4: `SphereGridView.PanelHeaderText` matches `eiAbmStart` (`Panel 4` = `WHITE MAGIC`, `Panel 5` = `BLACK MAGIC`) and every other Sphere Grid panel header matches its game list.
  - Item 5: `.pc-mod-title-row` / `.pc-mod-title-left` keep `.pc-mod-version` / `.pc-mod-badge` inline on the name line on both single-line and description rows across 85%/100%/150% and 16:9+4:3.
- **0 B/frame steady-state allocations:** verified via `AllocationWindowsRuleTests`, `BattleMenuListFitTests.SteadyBattleListWithFitLongLabelsAllocatesZero`, `BattleStatusChipTests.TooltipMoveAndOverflowStripSteadyFrameAllocateZero`, `TargetListDoomTagAllocatesNothingOnASteadyFrameOrATick`, and `AimingBoxDoomChipAllocatesNothingOnASteadyFrameOrATick`.

## Fix commits

- `8ab9404b5` Merge branch `ffxu-dev` into `lane/battle-ui-small`
- `4c59a1e92` `lane(battle-ui-small): fix swapped White/Black Magic counts in status reader`
- `59dd84f97` `lane(battle-ui-small): remove duplicate C# quote conversion in MessageView`
- `ccc9dc81d` `lane(battle-ui-small): keep status chips in-bounds and tooltip clear of chips`
- `1dd1a8df6` `lane(battle-ui-small): cover 85/100/150% at 16:9+4:3 and steady-frame allocs`
- `581f0766c` Merge branch `ffxu-dev` into `lane/battle-ui-small`
- `e6aec6299` `lane(battle-ui-small): keep .ui-copy on MenuList row text labels`
- `ffb101788` `lane(battle-ui-small): isolate quote test from global classic() singleton`
- `58923b237` `lane(battle-ui-small): destroy test FontAssets via TextCoreTestFonts`
- `370bc6123` `lane(battle-ui-small): refresh tooltip avoid rect from live chip container`

## Checks

- **Native clippy (`58923b237`, no native changes after):** `tools/native.sh clippy` — **0 warnings**.
- **Native tests (`58923b237`, no native changes after):** `tools/native.sh test linux` — **100% PASS** (`ffx-import` 72/72, `ffx-unity-core` lib 805/805 + all integration tests, 0 failures, 0 game-gated skips). Built and installed `libffx_unity_core.so` via `tools/native.sh build linux && tools/native.sh install-unity linux`.
- **Unity compile (`370bc6123`):** `tools/unity.sh check` — **FFXU compile ok** (0 errors).
- **Full EditMode suite (run once at `58923b237` for shared text/MenuList paths):** `tools/unity.sh test EditMode` — **4,986 passed, 0 failed, 39 skipped** (5,025 total).
- **Filtered EditMode suite (`370bc6123`):** `tools/unity.sh test EditMode "BattleMenu|BattleStatus|Sensor|ScanQuote|MessageView|SphereGrid|ModsPage|StatusPage|KernelText|SaveEditor|ResultsGearRowsTests|BugReportDragTests|TextCoreTestFontsTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` — **318 passed, 0 failed, 1 skipped** (note: `RealDataIsolation` logged `Inconclusive` because an unrelated live player was running on the host).
- **Linux player build (`370bc6123`):** `tools/unity.sh build linux64` — **Succeeded (0 errors)**.
- **Live checks (`370bc6123`, `x-boss --headless`, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-ui-small-review`, `--selftest-battle-ui-small --devsave=82 --mods --assume-focus --mute`, `log-scan: ok` 0 errors on all 3 runs):**
  - **1920x1080 (16:9) 150% UI scale:** **PASS** (exit 0; `chips row0=5+0, row1=10+5`, `pos=(353.06, 387.11)`, `avoid=(169.44, 480.56, 195.56, 34.44)`, `tipBound=(353.33, 387.22, 100.00, 89.44)`).
    - `01-mods.png`: All visible mod rows (both single-line `Airship Helper` and description rows `Blitzball top scorers`, `Blitz Scorers Editor`, `Boss bars`, `Capture helper`) show `1.0.0` inline on the name line.
    - `02-sg-white.png`: Header `WHITE MAGIC` above Cure, Cura, Curaga, NulBlaze, NulShock, NulTide, NulFrost, Scan, Esuna, Life, Full-Life, Haste, Hastega, Slow, Slowga, Shell.
    - `03-sg-black.png`: Header `BLACK MAGIC` above Fire, Thunder, Water, Blizzard, Fira, Thundara, Watera, Blizzara, Firaga, Thundaga, Waterga, Blizzaga, Bio, Demi, Death, Drain.
    - `04-battle-items.png`: 2-column Use item list (`Antarctic Wind 28`, `Petrify Grenade 5`, `Bomb Fragment 12`, `Sleeping Powder 1`, `Smoke Bomb 6`, `Al Bhed Potion 46`, `Lightning Marble 6`, `Grenade 15`, `Dragon Scale 1`, `Stamina Tablet 1`) with every count whole and no cut names.
    - `05-battle-chips.png`: Tidus shows all 5 chips (`Pro Shl Ref Hst Rgn`) with no `+1`; Kimahri saturates 2 rows (`Pro Shl Ref Hst Rgn ALife` / `N-Fir N-Wtr N-Ltn N-Ice +5`) completely inside the panel.
    - `06-battle-chips-tooltip.png`: Hovering `+5` shows `Shield / Boost / Power Break / Magic Break / Armor Break` cleanly above `ALife` with 4 pt clearance; `ALife` and `+5` are 100% unobstructed.
    - `07-battle-scan.png`: Scan of Rikku reads `She affectionately calls Yuna “Yunie” as a nickname.` with opening `“` and closing `”`.
  - **1920x1080 (16:9) 85% UI scale:** **PASS** (exit 0; `chips row0=5+0, row1=10+5`, `pos=(347.06, 848.94)`, `avoid=(165.69, 942.16, 194.12, 33.33)`, `tipBound=(347.06, 849.02, 100.00, 89.22)`).
    - `01-mods.png`..`07-battle-scan.png`: All 7 stills inspected; inline mod version chips on all rows, matching `WHITE MAGIC`/`BLACK MAGIC` headers and lists, whole item counts and names, 2-row chips (`ALife` and `+5` whole and unobstructed with tooltip cleanly above `ALife`), and `“Yunie”` with opening quote on Scan.
  - **1440x1080 (4:3) 100% UI scale:** **PASS** (exit 0; `chips row0=5+0, row1=10+5`, `pos=(361.67, 977.11)`, `avoid=(170.00, 1075.56, 206.67, 35.56)`, `tipBound=(362.22, 976.67, 104.44, 94.44)`).
    - `01-mods.png`..`07-battle-scan.png`: All 7 stills inspected; inline mod version chips, matching `WHITE MAGIC`/`BLACK MAGIC` headers, whole 2-column battle item counts/names, 2-row chips with `ALife` and `+5` completely unobstructed and tooltip cleanly above `ALife` (both before and after capture across 30 Hz game ticks), and `“Yunie”` with opening quote on Scan.

## Follow-ups

None.

## EditMode filter for land batch

```
BattleMenu|BattleStatus|Sensor|ScanQuote|MessageView|SphereGrid|ModsPage|StatusPage|KernelText|SaveEditor|ResultsGearRowsTests|BugReportDragTests|TextCoreTestFontsTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests
```
