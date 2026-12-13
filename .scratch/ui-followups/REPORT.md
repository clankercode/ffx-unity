ready cd089006a

# B256 ui-followups

Four follow-ups from B248 and B250, merged with `ffxu-dev` (`1efa3aa3a`). All changes stay in C# / USS / Rust unit tests (boot INI, UI Toolkit layout, source formatting, and existing snapshot/native checks — no Lua API surface needed).

## 1. Place-name pill language (B248 f)
- **Cause:** `MapView.Place` (`MapView.cs:589`) reads `MessageView.LanguageCode(s.World.Language)`, which comes from `GameSetting.ini`'s `Language=`. When `UserSettings.TextLanguage` was `""` ("Game default") and `GameSetting.ini` was missing or lacked `Language=` (every fresh `--devsave` / `--loadpack` / self-test sandbox), `GameSettings.PrepareGameSettings` omitted `Language=`, so `FFX.exe` booted in Japanese (`0`) while FFXU UI and Lua mods ran in English.
- **Fix (`50f5374f6`):** `GameSettings.cs:84-95,210-266` defaults missing `Language=` to `defaultLanguage` (fallback `"en"`) while preserving any existing `Language=` entry; `GameHost.cs:236-239` passes `SetupChoice.language` as fallback; `MapView.cs:588-589` refreshes immediately on language change.
- **Test:** `GameSettingsIniTests.MissingFileWithoutLanguageDefaultsToEnglishSoGameAndFfxuAgree` and `ExistingIniWithoutLanguageGetsDefaultLanguageAdded` (both failed RED on baseline: `test-red.xml`, missing `Language=en`; green after).
- **Pictures (devsave 51 `kami00`):** before default `pics/pill-before-default.png` (`雷平原・南部`), after default `pics/pill-after-default.png` (`Thunder Plains - South`), EN `pics/pill-after-en.png` (`Thunder Plains - South`), JP `pics/pill-after-jp.png` (`雷平原・南部`).

## 2. Sphere grid stats row at 4:3 (B250 a)
- **Cause:** `_panelBox` (`[V]: Display Status`, `panel=6, handler=0`) and `_inspectorBox` were `position: absolute` siblings of `_topBar` with USS `top: 74px`. `SyncDockLayout` read `_topBar.layout.yMax` from the previous frame and returned early on Frame 0 (`contentRect.height == 0`), so `[V]: Display Status` overlapped the stats row on Frame 0 at 4:3, 16:9, and 21:9, and lagged on header wrap.
- **Fix (`ea1ae8d61`):** `SphereGridView.cs:77-78,285-466,1015-1036` and `ffxu-sphere-grid.uss:138-165,327-420,520-535` place `_topBar` (`flex-shrink: 0`) and `_dockArea` (`flex-grow: 1; margin-top: 10px`) inside flex-column `_hudColumn`, anchoring docks to `top: 0` inside `_dockArea`.
- **Test:** `SphereGridViewTests.DockPanelsFlowBelowTopBarInHudColumnAndNeverOverlapStats` (failed RED on baseline: `sphere-hud-column` null; green after).
- **Pictures (devsave 109, Frame 0):** before `pics/grid-before-{4x3,16x9,21x9}.png` (all overlap `_topBar`); after `pics/grid-after-{4x3,4x3-jp,16x9,21x9}.png` (all clear 10 px below `_topBar`, including 3-row JP wrap at 4:3).

## 3. Grid stats are equipment-adjusted (B250 b)
- **Finding:** Primary sources (`upstream/ffx-rust/crates/ffx-sg/src/abmap.rs:775-805` `AbmapPadEntryDrawStat` `0x00a4fa30`, `ffx-battle/src/save_param.rs:175-266` `MsSetSaveParam` `0x007860f0`, `ffx-state/src/read.rs:1419-1421`) show `Snapshot.Save.Members[chr]` reads `ply_save +0x24/+0x28/+0x2f..+0x36`, which are already equipment-adjusted effective stats — matching both FFX's own Sphere Grid status screen and Status screen. No UI change needed; documented at `SphereGridView.cs:1361-1366`.
- **Tests (`ea1ae8d61`, `5833df7ae`):** `SphereGridViewTests.StatsRowMapsMaxHpMaxMpAndAllEightEffectiveStatsInSaveOrder` and native `status_overdrive::tests::status_reads_stats_equipment_elements_resistances_and_encodes` (`status_overdrive.rs:1540-1554`, asserting `ffx_state::read` returns boosted 572/18, not base 520/15).

## 4. MessageView.cs line lengths (B250 d)
- **Fix (`2a948a752`):** Wrapped all 100 lines over 120 chars in `MessageView.cs` (0 > 120 remain, zero behaviour change).
- **Test:** `MessagePagesTests.MessageViewHasNoLinesOver120Characters` (failed RED on baseline with 100 lines; green after).

## Checks (merged head `cd089006a`)
- `tools/unity.sh check`: `FFXU compile ok` (`check-merged.log`).
- RED baseline EditMode: 25 run, 21 passed, 4 failed (`test-red.log`, `test-red.xml`).
- GREEN EditMode (`GameSettingsIniTests|SphereGridViewTests|MessagePagesTests|MessageTextTests|MapLayersTests|RoomMapTests|PcSettingsTests`): 178/178 passed, 0 failed (`test-merged.log`).
- Native `tools/native.sh test status_overdrive` (3/3 passed, 0 skipped), `tools/native.sh clippy` (0 warnings), `tools/native.sh build linux` + `install-unity linux`.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3/3 exact map/update matches, mean RGB 9.303 / 6.918 / 6.683 (within 12/255; `sweep.log`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Boxes cleaned: `x-left` (292M) and `x-boss` (266M). Left in `.scratch/ui-followups/`: `pics/` (13 before/after PNGs, 14M) and check/run logs cited above.

## Owner check
- Thunder Plains (`devsave=51`, fresh data dir): place-name pill reads `Thunder Plains - South` by default and `雷平原・南部` with `--language=jp`.
- Sphere Grid (`devsave=109`) at 4:3, 16:9, and 21:9: `[V]: Display Status` sits clear below the stats row from Frame 0; stats match the Status screen (equipment-adjusted).
