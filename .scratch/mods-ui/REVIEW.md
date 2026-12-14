land with follow-ups
reviewed head 99f403351

# Independent Review: B357 (`mods-ui`)

## Findings and fixes (each fix in its own commit with a fail-first test)

1. **Mod setting label markup and newline injection** — Fixed in `f51b681dd` (`lane(mods-ui): disable rich text and strip newlines on mod labels`).
   - `PcMenuChoiceRow` option `Button`s and `PcMenuModCard` buttons (checkbox and `Int` stepper) left UI Toolkit `enableRichText` at its default (`true`), allowing Lua mods to inject `<color=...>` / `<b>` / `<size=...>` markup via `ffxu.ui.settings` `labels` or `label`. `ModHost.Api14.SettingsDefCall` also clipped setting labels, descriptions, and Bool/Choice labels without `OneLine(...)`, allowing embedded `\r`/`\n` breaks.
   - Fix: set `enableRichText = false` on all `PcMenuChoiceRow` and `PcMenuModCard` buttons, and sanitized `SettingsDefCall` strings through `Clip(OneLine(...), ...)`.
   - Regression test: `ModsPageUiTests.ModDescriptionAndSettingLabelsCapLengthStripNewlinesAndDisableRichText` (failed before fix, passes after).

2. **Back/Esc and mouse-back skipped closing an open mod drawer** — Fixed in `efffea349` (`lane(mods-ui): close open mod drawer on Back/Esc before leaving page`).
   - `OptionsPanel.Back()` always jumped straight to the category rail (`_inRows = false`), leaving an open Settings › Mods card drawer open when Back/Esc/pad B/mouse-back was pressed from an inner setting or expanded card header.
   - Fix: `OptionsPanel.Back()` now collapses an expanded `ModCard` and focuses its card header first, then leaves rows to the category rail on the next Back, then closes Settings.
   - Regression test: `ModsPageUiTests.BackClosesOpenModDrawerBeforeLeavingRowsAndSettings` (failed before fix, passes after) + live Esc check in `ModsUiSelfTest`.

3. **Settingless mod card could start in expanded state** — Fixed in `a2e476dcc` (`lane(mods-ui): never leave settingless mod card in expanded state`).
   - When a mod previously in `_expandedModIds` was recreated with 0 settings (e.g. off/errored after reload), `PcMenuModCard` left `_expanded = true`, keeping `pc-mod-card-open` and triggering `WarnClip` when disabled.
   - Fix: enforce `_expanded = false` whenever a card has 0 settings in both the constructor and `SyncFromModel`.
   - Regression test: `ModsPageUiTests.CardWithNoSettingsNeverStartsExpandedOrShowsOffWarning` (failed before fix, passes after).

4. **Missing status notes on `Anti-aliasing` and `Lua mods`** — Fixed in `a2e1c1083` (`lane(mods-ui): restore AA MSAA-unavailable and Lua mods status notes`).
   - Migrated `Graphics › Anti-aliasing` omitted the `"MSAA unavailable"` status note when MSAA was saved on a device without MSAA depth resolve, and `Mods › Lua mods` omitted the `"On/Off (this run)"` note when `ModsForRun` differed from the saved setting without `--mods`/`--no-mods`.
   - Fix: restored both status notes via `OptionsPanel.AntiAliasingStatusNote` and `OptionsPanel.LuaModsStatusNote`, and expanded `SettingsChoiceGroupsTests.EveryChoiceRowFitsItsLabelsWithoutTruncationOnEveryPage` to 12 cases across `1024x768`, `1280x720`, `1920x1080`, `2560x1080` at `100%` and `162%` Interface scale in both Remastered and Classic looks.
   - Regression test: `SettingsChoiceGroupsTests.AntiAliasingShowsMsaaUnavailableNoteWhenDeviceLacksMsaa` (failed before fix, passes after).

5. **`PcMenuChoiceRow` overflow at 162% Interface scale with wide `(command line)` header** — Fixed in `99f403351` (`lane(mods-ui): wrap ChoiceRow button line instead of overflowing at max scale`).
   - Caught during the live `1280x720` at `162%` Interface scale run: `Display › Window mode  (command line)` overflowed its row by `6.1 px` (`840.3..922.8` in `322.5..916.7`) because `.pc-choice-line` had `flex-shrink: 1; min-width: 0;`, allowing Yoga to shrink it narrower than its `flex-shrink: 0` `.pc-choice-group` instead of wrapping the button line under the header.
   - Fix: changed `.pc-choice-line` in `pc-menu.uss` to `flex-shrink: 0; max-width: 100%;` so button groups wrap cleanly underneath wide headers while still wrapping multi-group rows within 100% row width.
   - Regression test: `SettingsChoiceGroupsTests.ChoiceRowWithCommandLineSuffixWrapsInsteadOfOverflowingAtMaxScale` (failed before fix, passes after) + live `1280x720 @ 162%` pass and visual inspection.

6. **Self-test expansion for live review checks** — Added in `6c2cd1934` (`lane(mods-ui): verify 5 migrated rows and Esc drawer close in self-test`).
   - Extended `ModsUiSelfTest` to verify live game reactions across 5 migrated rows (`VSync`, `Shadows` + runtime URP pipeline copy, `Look`, `Game speed`, `boss-bars` on/off), Esc closing an open mod drawer first, and `--mods-ui-scale`.

## Audit summary

- **Branch sync**: At review start, `lane/mods-ui` was already up to date with `ffxu-dev` (`0fb5a83f5`, 0 commits behind via `9dcdab46e`).
- **56 migrated Settings rows**: Audited every row against its pre-B357 `Choice(...)` stepper across Display (7), Graphics (21), Audio (2), Game (13 + pre-existing `Game speed`), Controls (2), Interface (9), and Mods (2) — order, defaults, live apply side effects, restart notes, CLI overrides/greyed state, and `visible`/`enabledWhen` rules match after Fix 4.
- **Mods page & modding safety**: Verified disabling a mod preserves `DeclaredSettings` and `Settings` while clearing MoonSharp `OnChange` closures, edits persist to `mod-settings/<id>.toml` and reload when re-enabled (including after restart), error card and Reload all work, B62/B91 budgets are unchanged, and `mod.toml` `description` plus Lua Bool/Choice/Int labels are length-capped, single-line, and rich-text-disabled after Fix 1.
- **Input & focus**: Verified keyboard, pad, and mouse reach every row and card; focus never enters a closed drawer or hidden row; wheel steps button groups only on `Game speed` (`wheelSteps: true`) and scrolls Settings/Mods everywhere else; Back/Esc/mouse-back closes open mod drawers first after Fix 2.
- **Layout**: Verified `.scratch/mods-ui/shots/` (16:9 and 21:9, Remastered and Classic), EditMode Yoga `LayoutReport` across `1024x768`, `1280x720`, `1920x1080`, `2560x1080` at `100%` and `162%` Interface scale in both looks, and live runs at `1024x768` (`--language=de`), `1280x720` (`162%` scale), and `1920x1080`. No clipping or overlap after Fix 5.
- **Cost & animations**: Idle Settings and open Mods page allocate `0 B/frame` (`OptionsPanel.Tick` and `PcMenuChoiceRow.Tick`); all animations run on `Time.realtimeSinceStartupAsDouble` and stop cleanly when settled.
- **`OptionsPanel.ApplyGraphics` Play-mode guard**: Confirmed `Application.isPlaying` is always `true` in player builds (including `BeforeSceneLoad`), skips only in Editor EditMode, and live-verified `GraphicsSettings.currentRenderPipeline` is the `(runtime)` URP copy in the Linux player build.

## Checks (on `99f403351`)

- `tools/unity.sh check`: **FFXU compile ok**.
- `tools/unity.sh test EditMode "Options|PcMenu|Mods|Modding|BossBars|ButtonRow|Settings|UssStyleSheet|QuitCodes"`: **403 passed, 0 failed, 1 skipped** (env-gated).
- `python3 -I tools/check-privacy.py`: **privacy: clean**.
- Live `--selftest-mods-ui` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mods-ui-review`, devsave 7, `--mods`, `--assume-focus`, 0 exceptions/errors):
  - `x-boss --headless --size 1024x768 --language=de` (on `6c2cd1934`): **PASS** (56/56 Settings + boss-bars ChoiceRows fit, Esc drawer close, keyboard/pad walks, 5 live migrated-row reactions, idle `0 B/frame`; stills inspected).
  - `x-boss --headless --size 1280x720 --mods-ui-scale=162` (on `99f403351`): **PASS** (56/56 Settings + boss-bars ChoiceRows fit including wrapped `Window mode (command line)`, Esc drawer close, keyboard/pad walks, 5 live migrated-row reactions, idle `0 B/frame`; stills inspected).
  - `x-boss --headless --size 1920x1080` (on `99f403351`): **PASS** (56/56 Settings + boss-bars ChoiceRows fit, Esc drawer close, keyboard/pad walks, 5 live migrated-row reactions, idle `0 B/frame`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mods-ui-review tools/xleft.sh --host x-left sweep 7 15 27` (on `99f403351`): **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255 — save 7 `mean=9.263` (18.4 s), save 15 `mean=6.889` (21.5 s), save 27 `mean=6.681` (19.1 s).
- Remote boxes cleaned (`--host x-left clean --all`, `--host x-boss clean --all`); temporary local `.scratch/xleft`, `.scratch/sweep`, and `.scratch/unity-*` removed.

## Follow-ups

- While this review ran, `ffxu-dev` advanced past `0fb5a83f5` to `f7ecfbbf6`, adding three rows to `OptionsPanel.cs`: B344 `Skip cutscene button` (`Choice`), B356 `Music in the Esc menu` (`Choice`), and B359 `Menu repeat speed` (`ChoiceRow`). When landing `lane/mods-ui` into `ffxu-dev`, resolve the `OptionsPanel.cs` merge and migrate the two newly landed boolean rows (`Skip cutscene button`, `Music in the Esc menu`) to `ChoiceRow` per the B357 `RULES.md` rule.

## Owner check

- **Settings › Mods cards and button groups across Settings** (lane B357 `mods-ui`, reviewed `99f403351`): Open Esc › Settings › Mods (with `--mods`), toggle a mod card checkbox and expand/collapse its settings drawer (press Esc inside an open drawer to confirm it closes the drawer before leaving rows, and toggle Boss bars off while open to verify the animated amber warning), browse Display / Graphics / Audio / Game / Controls / Interface at both 100% and 162% Interface scale to confirm all short enums/bools render as high-contrast button groups with clean wrapping and live apply.
