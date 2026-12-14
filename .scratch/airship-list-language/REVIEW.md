land
reviewed head 1ecb755dd

## Summary

Independent review of lane B329 (`airship-list-language`) against `upstream/ffx-rust` (`h3_glue15.rs`, `tolib.rs`, `files.rs`, `m5r_r.rs`, `config.rs`), `FFX.exe` (read-only), and `FFX_Data.vbf` (read-only).

- **Game tables verified.** Byte-level check of `FFX.exe` (`LANGUAGE_CASES` at `0x00640394` + `HIKU_NAMES`) matches `LocalizedAssets.Hiku21NameForLanguage` exactly (`0→hiku21`, `1→hiku22`, `2→hiku24`, `3→hiku26`, `4→hiku23`, `5→hiku25`, `9→hiku29`, `10→hiku28`, `11→hiku30`, `18→hiku27`, fallback `hiku21`), and all 10 folders `hiku21..hiku30` exist in `FFX_Data.vbf`. `MenuFolderForLanguage` (`menu*`, all 8 `icon.dds.phyre` sheets present), `HelpFolderForLanguage` (`help*`), and `UseChineseMagicTextures` (`magic_0697`/`magic_0698` `tex_cn/d3d11/15072..15136_*.dds.phyre` verified present) match `ffx-rust` and add sane handling for language `11` and unknown/uninitialized (`0xff`) fallbacks.
- **Logical `MapLevel` preserved.** `World.Level` / `StateView3D.MapLevel` stays `/map/hiku/hiku21/` across room load hold, minimap/walkmesh (`ClassicMapGameData`), room graph, lighting/shadows/water/foliage/fire/underwater tables, saves, and bug reports, while `StateView3D._mapAssetLevel` loads `/map/hiku/hiku22..30/` for 3D map, 2D layers, and texture animations.
- **Look & language switching.** Text language is restart-gated in FFXU (`OptionsPanel`), while live `World.Language` transitions (such as `0xff`→active language at boot) reload cleanly in `StateView3D.UpdateMap` + `MapLayers.Load`/`Show` without mixing two languages' layers. Classic/Remastered switching (`F7`) keeps the UI prerender overlay flat on `_model` without stale caches.

## Findings & Fixes

1. **Per-frame heap allocations in `LocalizedAssets.MapLevel` and `MapPrefetch` shown-asset tracking (`53999319d`).**
   - `LocalizedAssets.MapLevel("/map/hiku/hiku21/", 1)` allocated 3 strings via `Substring`+concat on every frame from both `StateView3D.UpdateMap` and `MapPrefetch.Tick` (6 allocations/frame on the NavMap). Added a zero-allocation fast path returning static literals for canonical `/map/hiku/hiku21/`.
   - Passed `StateView3D._mapAssetLevel` directly into `MapPrefetch.Tick` so `DrainStale` cannot unload the currently displayed localized asset if `World.Language` changes before `ShowMap`, and guarded stale-load map unload in `StateView3D.UpdateMap` against unloading active/parked assets.
2. **`MapLayers` passed localized asset path to `RebuiltRoom` (`48aac7102`).**
   - `MapLayers.TickRebuilt` constructed `RebuiltRoom` with `_shown` (now the localized asset folder `/map/hiku/hiku22/`) rather than logical `MapLevel` (`/map/hiku/hiku21/`), which would miss `ClassicMapGameData` (only `hiku21` has event/camera/walkmesh data) if rebuilt. Threaded `logicalLevel` through `MapLayers.Show(assetLevel, logicalLevel)` and preserved it on late `Show(_shown, _logicalLevel)` ticks.
3. **Fallback deduplication & failure recovery (`d88934ff2`).**
   - `ItemIcons` and `HelpDiagramCache` checked `lang != 1` rather than comparing the resolved folder to `menu_us`/`help_us`, causing an unknown language that already resolved to `menu_us`/`help_us` to request the same fallback twice. Also allowed `ItemIcons` to retry if `World.Language` changes after an earlier failed load.
4. **Missing tests (`2efbfe593`).**
   - Added `AllocCounter` zero-allocation tests in `LocalizedAssetsTests.cs` covering `LocalizedAssets.MapLevel`, `MenuFolderForLanguage`, `HelpFolderForLanguage`, `UseChineseMagicTextures`, `ItemIcons.Tick`, `SlotsAtlas.EnsureLoading`, and `HelpDiagramCache.TryGetOrRequest`, plus `SlotsAtlas.SameLanguageSheets` tests for Chinese `tex_cn` switching.
5. **Merged `ffxu-dev` (`6869741d3`, `1175dc826`, `1ecb755dd`).** Clean merges, zero conflicts.

## Verification

- **Compile check:** `tools/unity.sh check` — `FFXU compile ok` on `1ecb755dd` (log `.scratch/unity-CompileAll.log.TLewP2fX`).
- **EditMode tests:** `tools/unity.sh test EditMode "LocalizedAssets|MapLayers|ClassicLayer|Language|Texture|RoomGraph|Overdrive|HelpDiagram|Arena|ItemIcons|SelfTestRetapGuard"` — **195/195 passed** (0 failed, 0 skipped; `.scratch/unity-EditMode.W3yjut61.xml`).
- **Live on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-list-language-review`, player `2efbfe593`, `--devsave=108`):**
  - English default Remastered (`20261214-154321-200605`): PASS, exit 0, 0 errors; logged `map /map/hiku/hiku21/ [assets /map/hiku/hiku22/] shown` and `531 of 531 frame texture(s) read`.
  - English default Classic (`20261214-155838-569124`, `--exclusive --timeout 90` to prevent concurrent windowed runs stealing Wayland focus during Save Sphere input): PASS, exit 0, 0 errors.
  - **Pictures inspected:**
    - Reviewer captures (`.scratch/airship-list-language/review-pics/`): `rev-en-remastered-main.png`, `rev-en-remastered-list.png`, `rev-en-classic-main.png`, `rev-en-classic-list.png` — all show English `List`/`Input`/`Search` buttons and English destination list (`Sin`, `Baaj Temple`, `Besaid Island`, ...).
    - Lane captures (`.scratch/airship-list-language/pics/`): `en-remastered-main.png`, `en-remastered-list.png`, `en-classic-list.png`, `fr-remastered-main.png` (`Liste`/`Code`/`Recherche`), `jp-remastered-main.png` (`リスト`/`インプット`/`サーチ`), compared against owner bug screenshot.
- **Sweep:** `tools/xleft.sh --host x-left sweep 7 15 27` — **3/3 PASS**, 3/3 exact map/update matches, median/worst mean RGB diff `6.896 / 9.258` (`.scratch/sweep/report.md`).
- **Cleanup:** Cleaned `x-left` (`Removed /data/shared/ffxu-runs/airship-list-language-review (357M)`) and `x-boss`; restored re-saved `Settings/*.asset`.

## Follow-ups

None blocking. Note for future self-test runs on shared `x-left`: concurrent windowed players on Wayland can steal focus from `AirshipLanguageSelfTest` during Save Sphere `ScanInput` (causing a 5 s stall on map 322 until focus returns); not a regression of this lane.
