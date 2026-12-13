land with follow-ups
reviewed head 606a0c57c (lane cd089006a + merge of ffxu-dev ad43134e1)

# B256 ui-followups review (Opus, medium)

All four items hold up. No code fixes were needed; the only review commit is the ffxu-dev merge (606a0c57c, docs/backlog
plus B255's hook-census, no conflicts) and this file.

## 1. Language default (GameSettings.cs, GameHost.cs, MapView.cs)
- **Where it writes:** `PrepareGameSettings` has one runtime caller (`GameHost.StartGame`, `Paths.Documents` =
  `<data>/documents`), plus `SetGameLanguage` from SetupFlow (`_documents`, same folder). Every write goes through
  `ClaimSandbox` first: it refuses Steam/compatdata path segments, overlap with the game folder, the user's Documents,
  and any non-empty folder without the sandbox marker. Owner data dir, `--devsave`, `--loadpack` and self-test
  sandboxes all resolve to `Paths.Data/documents`; none can reach the game folder or Steam.
- **Existing `Language=` kept:** `HasIniKey` (BOM- and case-tolerant, same match as `SetIniKey`) skips the fallback when
  a line exists; only an explicit `--language`/Text language overrides it. Tested by
  `MissingFileUsesSetupChoiceFallbackAndExistingLanguageWinsOverFallback`.
- **Fallback:** `SetupChoice.language` is what the setup flow wrote and what `Ui.BuildDeferred` loads fonts for, so it is
  the right source; `SetupChoice.language` defaults to `"en"`, SetupFlow's dropdown defaults to `en`, and FFXU's own UI
  falls back to English, so `"en"` when empty or unknown is consistent. Invalid codes normalise to `en`.
- **Pill refresh:** `MapView.Place` now computes `LanguageCode(byte)` (a constant-string switch, no allocation) every
  call and bypasses the 0.25 s throttle only on a change. No per-frame cost added.
- **RED rerun (mine):** reverting only the two fallback lines (`initial.Add($"Language={code ?? fallback}")` and the
  `!HasIniKey` branch) makes 7 GameSettingsIniTests fail (`review/test-red.xml`). Note: a whole-file revert to ffxu-dev
  doesn't compile (new 4-arg overload), so the lane's own "RED baseline" could only have been a partial revert.

## 2. Sphere grid flex column
- Pictures (cropped and zoomed): before, the `[V]` panel overlaps the stats row by about 12 px at 4:3 and touches it at
  21:9; after, it sits 10 px clear at 4:3, 16:9 and 21:9, right edge unchanged (panel `right: 0` inside a column with
  `right: 18px`, the old `right: 18px`). My own 4:3 run on the merged head (x-boss, devsave 109,
  `--selftest-sphere-grid=panel-navigation`, PASS; `review/grid-4x3/`) shows the same: STATUS dock clear of the stats
  row from the first shot.
- Nothing else moves: the node info card, hint line and zoom toolbar at the bottom are pixel-identical before/after
  (`review/crops/bottom-before-vs-review.png`); the hover card, footer, toolbar and labels stay on `_root`.
- **Picking:** `_hudColumn` and `_dockArea` are `PickingMode.Ignore`, so empty column space passes to `_canvasEl`
  (which owns the PointerDown handler); only the top bar, panel and inspector (Position, as before) take clicks.
- RED rerun: putting the docks back on `_root` fails `DockPanelsFlowBelowTopBarInHudColumnAndNeverOverlapStats`.

## 3. Stats claim
- Confirmed in `upstream/ffx-rust`: `ffx-state/src/read.rs` `save()` reads `max_hp +0x24`, `max_mp +0x28`,
  `stats +0x2f..+0x36`; `ffx-battle/src/save_param.rs` (`MsSetSaveParam`) writes exactly those fields after applying
  equipment auto-abilities; `ffx-sg/src/abmap.rs` `abmap_pad_entry_draw_stat` (the game's own grid stat panel) reads
  the same offsets. Base values live at `+0x04/+0x08/+0x0c..`. So the row already matches the game's sphere grid.
- The native test plants base HP 520 / Str 15 at the base offsets and 572 / 18 at the effective ones, then asserts
  the snapshot returns 572/18 and `!= base`: a read from the base offsets would fail it. 3/3 pass.

## 4. MessageView.cs wrap
- Token compare (strings/chars/words/punctuation, comments split out) against ffxu-dev: code tokens identical except
  two added trailing commas in object initializers (`name = "ffxu-message-more",` and `"ffxu-bare-band",`), which
  change nothing; comment text identical with whitespace ignored. 0 lines over 120 remain (2144 lines).
- The 120-column test reads one file under `Application.dataPath` (EditMode only, never in a player), is cheap and
  names only MessageView.cs, so it cannot break on other files. RED rerun with the old file: it fails.

## 5. Outside the brief
- Nothing else in the diff. The `RenderStats` doc comment and REPORT.md are the lane's own.

## Checks (head 606a0c57c)
- `tools/native.sh build linux` + `install-unity linux` (needed after the merge brought `hook_census.rs`); `clippy` 0
  warnings; `test status_overdrive` 3/3, 0 skipped.
- `tools/unity.sh check`: FFXU compile ok.
- EditMode `GameSettingsIniTests|SphereGridViewTests|MessagePagesTests|MessageTextTests|MapLayersTests|RoomMapTests|PcSettingsTests`:
  178/178 passed (`review/test-green.xml`). RED (mutations above): 27 run, 9 failed.
- Player built at 606a0c57c, synced to x-left and x-boss (both report 606a0c57c).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, mean RGB 9.401 / 6.927 / 6.683.
- Both boxes cleaned (`ui-followups-review`: x-left 292M, x-boss 254M).

## Follow-ups (not blocking)
- a. The sphere grid's docks lost the old 160 px minimum height (`maxH = Max(160, area - dockTop - 114)`); with
  `max-height: 100%` inside a column that ends 114 px above the bottom, a very short window can squeeze the panel
  below 160 px. Add `min-height` on `.sg-panel`/`.sg-inspector` if anyone sees it.
- b. `SyncDockLayout` now only feeds `_lastDockTop` (the character-tag safe top) and `dockMoved`; the fallback branch
  that reads `_topBar.layout.yMax` is dead once the column has laid out. It could be simplified to read
  `_dockArea.worldBound.y`.
- c. The default sphere-grid self-test mode (`explore`) stalled walking to an NPC on devsave 109 at 4:3 (before the
  grid opens, so likely not this lane; not rerun on ffxu-dev; `panel-navigation` passes).
- d. Owner check: start a fresh FFX Unity data folder with "Game default" text language and confirm the Thunder Plains
  pill reads English; switch to JP and back.
