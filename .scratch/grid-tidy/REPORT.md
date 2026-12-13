ready f297f2ca8

# B259 grid-tidy

Sphere Grid and USS follow-ups from B256 and release 149, merged with `ffxu-dev` (`9554d6b2d`). All changes stay in USS, UI Toolkit layout, and C# EditMode/self-test code (no Lua API surface needed).

## 1. Unsupported USS values & importer test
- **Cause:** USS lacks `align-items: baseline` and `-unity-text-align: top-left`; Unity warned and dropped them on import. Census of all 18 `.uss` files under `Assets/FFXU/` found 7 warnings in 5 files.
- **Fix (`00cd3025d`):** `align-items: flex-end` in `ffxu-sphere-grid.uss:132`, `ffxu-battle.uss:367,466`, `ffxu-party-picker.uss:194,250`, `ffxu.uss:166`; `-unity-text-align: upper-left` in `pc-menu.uss:83`.
- **Test:** `UssStyleSheetTests.AllFfxuStyleSheetsImportWithoutErrorsOrWarnings` runs `StyleSheetImporterImpl` over all 18 files (RED: 7 warnings, `uss-red.xml`; GREEN: 0 warnings, `uss-green.xml`).

## 2. Dock minimum height (B256 a)
- **Cause:** `.sg-dock-area` had `min-height: 0`, allowing `.sg-panel`/`.sg-inspector` (`max-height: 100%`) to squeeze below 160 px in very short windows.
- **Fix (`549133ca6`):** `min-height: 160px` on `.sg-dock-area` (`ffxu-sphere-grid.uss:150`), matching old `Max(160, area - dockTop - 114)` while keeping compact panels shrink-wrapped and clear of `.sg-topbar`.
- **Test:** `SphereGridViewTests.DockAreaKeepsMinimum160PxHeightWithoutReintroducingTopBarOverlap` (RED `dock-red.xml`; GREEN `dock-green.xml`).

## 3. SyncDockLayout dead branch (B256 b)
- **Cause:** `SphereGridView.SyncDockLayout` kept a dead `_topBar.layout.yMax` fallback.
- **Fix (`549133ca6`):** Simplified `SphereGridView.cs:1015-1026` to read `_dockArea.worldBound.y`, keeping `_lastDockTop` and `dockMoved` semantics.
- **Test:** `SphereGridViewTests.SyncDockLayoutUsesDockAreaWorldBoundAndTracksDockAndHeightChanges` (RED `dock-red.xml`; GREEN `dock-green.xml`).

## 4. `explore` self-test stall (B256 c)
- **Cause:** On `devsave=109` (`map=203` `sins02`), `SphereGridSelfTest.TargetAt` picked inactive party slot `id=2` at `(0,0,0)` and walked into a random battle (`explore-before.log`, FAIL after 5 s stall).
- **Fix (`46464ef96`):** `SphereGridSelfTest.cs:128-161,923-941` restricts `TargetAt` to Rikku (`id=41`) or positioned non-party actors on map 71, routes `explore` through the field menu off tutorial maps, and fails fast on `s.World.Battle`.
- **Test:** `SphereGridViewTests.ExploreSelfTestIgnoresParkedPartyActorsAndUsesFieldMenuOffTutorialMap` (RED `explore-red.xml`; GREEN `editmode-final.xml`); live `--devsave=109 --selftest-sphere-grid=explore` at 4:3 PASS in 54 s (`zooms 0x7`, `explore-after.log`).

## Checks & pictures (`f297f2ca8`)
- `tools/unity.sh check`: `FFXU compile ok`; full player build: `Succeeded (0 errors)`, 0 USS warnings.
- EditMode `SphereGridViewTests|UssStyleSheetTests`: 11/11 PASS (`editmode-final.xml`).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3/3 exact map/update matches, mean RGB 9.265 / 6.926 / 6.683 (within 12/255).
- Pictures (`pics/`): `before/after-4x3-{browse,items}.png`, `compare-4x3-stats-3x.png` (stats bottom-aligned), `before-1280x600-{browse,items}.png`, `after-1280x600-{browse,command}.png` (clear below top bar, compact panels unstretched).
- `python3 -I tools/check-privacy.py`: `privacy: clean`. Cleaned `x-left` (292M) and `x-boss` (342M). Left in `.scratch/grid-tidy/` (3.7M): cited `pics/`, RED/GREEN XMLs, `explore-{before,after}.log`, `STATE.md`, `PROMPT.md`, `REPORT.md`.

## Owner check
- Open Sphere Grid on `devsave=109` at 4:3 and 1280×600: stat labels and numbers sit bottom-aligned, and `[V]: Display Status` / Command / Use Sphere docks stay clear below the stats row.
