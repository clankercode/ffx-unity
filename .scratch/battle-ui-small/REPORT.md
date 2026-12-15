ready 618087d31

# Lane B424 (`battle-ui-small`) Report

## Commits

- `6af979788` — `lane(battle-ui-small): apply opening-quote rule to all text paths`
- `74c18fe85` — `lane(battle-ui-small): fix Sphere Grid White/Black Magic headers`
- `1dcc46c8d` — `lane(battle-ui-small): keep Mods version tags inline on name line`
- `498bd8667` — `lane(battle-ui-small): keep battle counts whole and 2-row status chips`
- `618087d31` — `lane(battle-ui-small): verify all 5 items in live self-test`

## Brief Items (Fixed as Classes, Failing Test First)

1. **Battle counts whole; long names fit before `"…"`** (`ffxu-battle.uss`, `ffxu.uss`, `MenuList.cs`, `Battle/BattleListRowFit.cs`): scoped battle truncation to `.ui-row-label`, keeping `.ui-count`/`.ui-cursor`/`.ui-gear-mark` at `flex-shrink: 0; text-overflow: clip;`. `MenuList.FitLongLabels` steps long names through `20→18→16px` and two compact lines (`13.5px`) before ellipsis. Test: `BattleMenuListFitTests`.
2. **2-row status chips + hover tooltips** (`Battle/BattleStatusChipStrip.cs`, `Battle/BattleStatusTooltip.cs`, `BattleStatuses.cs`, `BattleMenuView.cs`, `SensorView.cs`): shared 2-row greedy packer (`PackRows`) for `#targets` and `#sensor-status-pills`; hover tooltips (`UiOrder.AddUnderBattleModal`) show full status names per chip and all hidden statuses on `+N`, bottom-left anchored at the pointer (`PlaceBottomLeftAtPointer`), zero steady-frame allocations. Test: `BattleStatusChipTests`.
3. **Opening quotes on Scan and all text paths** (`classic.rs`, `abi/classic.rs`, `Text/QuoteRules.cs`, `MessageView.cs`, `Ui.cs`): routed `ffxu_decode_text` and `Classic` display lookups through `decode_for_display` (`message_text::display`), keeping `Classic::decode` lossless for editors/name-entry; mirrored in C# `QuoteRules` + `MessageView.Markup`. Tests: `decode_text_turns_opening_double_quotes_by_context`, `ScanQuoteTests`.
4. **Sphere Grid magic headers** (`SphereGridPanel.cs`, `SphereGridView.cs`): fixed panel 4 → `"WHITE MAGIC"` (kind `0x45`) and panel 5 → `"BLACK MAGIC"` (kind `0x44`) per `eiAbmStart`, named all panel constants, hashed `Handler` in `PanelKey`. Test: `SphereGridViewTests.EverySphereGridPanelHeaderMatchesItsGameList`.
5. **Mods version tags inline** (`pc-menu.uss`): `flex-wrap: nowrap; flex-grow: 1;` on `.pc-mod-title-left`, `flex-wrap: nowrap` on `.pc-mod-title-row`, `flex-shrink: 0; white-space: nowrap;` on `.pc-mod-version`/`.pc-mod-badge`. Test: `ModsPageUiTests.VersionTagsStayInlineOnNameLineAcrossAllModRowsAndScales`.

## Verification

- **Native:** `decode_text_turns_opening_double_quotes_by_context` (red→1/1 pass), `message_text` (pass), `clippy` (0 warnings), `build linux` + `install-unity linux`.
- **EditMode:** 7/7 new tests failed red first; brief filter **196 passed, 0 failed, 1 skipped** (197 total); guard re-runs **27 passed, 0 failed** and final `QuitCodes|SelfTestRetapGuard` **15 passed, 0 failed**.
- **Privacy:** `python3 -I tools/check-privacy.py` clean.
- **Live (`tools/xleft.sh --host x-boss`, `--devsave=82`, 1920×1080 at 85% and 150%, `--selftest-battle-ui-small`):** both exited **0 (PASS)**, `log-scan: ok` (0 errors). Stills (`01-mods.png`, `02-sg-white.png`, `03-sg-black.png`, `04-battle-items.png`, `05-battle-chips.png`, `06-battle-chips-tooltip.png`, `07-battle-scan.png`) in `.scratch/battle-ui-small/stills-85/` and `.scratch/battle-ui-small/stills-150/`. Run folders cleaned (`xleft.sh clean --all`).

## Follow-ups

- Out of scope: `native/ffx-unity-core/src/status_overdrive.rs:815-816` reads `0x44` for `white_learned` and `0x45` for `black_learned`, opposite to `sub_page` line 839 and `eiAbmStart` (`0x45` White / `0x44` Black).
